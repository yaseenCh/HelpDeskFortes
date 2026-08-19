using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SupportDesk.Application;
using SupportDesk.Application.Abstractions;
using SupportDesk.Infrastructure;
using SupportDesk.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace SupportDesk.IntegrationTests;

/// <summary>Shared PostgreSQL container for the whole test collection.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public PostgreSqlContainer Container { get; } = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .Build();

    public async Task InitializeAsync() => await Container.StartAsync();

    public async Task DisposeAsync() => await Container.DisposeAsync();

    /// <summary>Creates a fresh database on the shared server and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var dbName = $"sd_{Guid.NewGuid():N}";
        await using var connection = new Npgsql.NpgsqlConnection(Container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE \"{dbName}\"";
        await command.ExecuteNonQueryAsync();
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(Container.GetConnectionString()) { Database = dbName };
        return builder.ConnectionString;
    }
}

[CollectionDefinition("postgres")]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>;

public sealed class TestCurrentUser : ICurrentUser
{
    public bool IsAuthenticated => true;
    public Guid? UserId { get; set; }
    public string? Email { get; set; } = "tester@supportdesk.local";
    public string DisplayName { get; set; } = "Test Consultant";
    public bool IsAdmin { get; set; } = true;
    public string AuditName => Email ?? DisplayName;
}

/// <summary>Builds a full application service provider (Application + Infrastructure)
/// against a fresh migrated database, with the development email transport.</summary>
public sealed class AppHost : IAsyncDisposable
{
    public ServiceProvider Services { get; }
    public string ConnectionString { get; }
    public string StoragePath { get; }

    public TestCurrentUser CurrentUser => (TestCurrentUser)Services.GetRequiredService<ICurrentUser>();

    private AppHost(ServiceProvider services, string connectionString, string storagePath)
    {
        Services = services;
        ConnectionString = connectionString;
        StoragePath = storagePath;
    }

    public static async Task<AppHost> CreateAsync(PostgresFixture fixture, Dictionary<string, string?>? extraConfig = null)
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        var storagePath = Path.Combine(Path.GetTempPath(), $"sd-store-{Guid.NewGuid():N}");

        var config = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connectionString,
            ["Storage:Provider"] = "Local",
            ["Storage:LocalRootPath"] = storagePath,
            ["Mailbox:SupportMailbox"] = "support@company.com",
            ["Mailbox:DisplayName"] = "Support",
            ["Security:TokenSigningKey"] = "integration-test-signing-key",
            ["Security:PublicBaseUrl"] = "https://test.supportdesk.local",
            ["Ticketing:TicketPrefix"] = "SUP",
        };
        if (extraConfig is not null)
        {
            foreach (var (key, value) in extraConfig)
            {
                config[key] = value;
            }
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(config).Build();

        var currentUser = new TestCurrentUser();
        var services = new ServiceCollection();
        services.AddLogging(b => b.ClearProviders().AddProvider(NullLoggerProvider.Instance));
        services.AddSupportDeskApplication();
        services.AddSupportDeskInfrastructure(configuration, isDevelopment: true);
        services.AddSingleton<ICurrentUser>(currentUser);

        var provider = services.BuildServiceProvider();
        var result = new AppHost(provider, connectionString, storagePath) { };

        using (var scope = provider.CreateScope())
        {
            var initializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
            await initializer.InitializeAsync(applyMigrations: true, seedDevelopmentData: true);
        }

        return result;
    }

    public IServiceScope NewScope() => Services.CreateScope();

    public SupportDesk.Infrastructure.Development.DevelopmentEmailProvider EmailProvider
        => (SupportDesk.Infrastructure.Development.DevelopmentEmailProvider)Services.GetRequiredService<IEmailProvider>();

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        try
        {
            if (Directory.Exists(StoragePath))
            {
                Directory.Delete(StoragePath, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Builders for synthetic incoming emails.</summary>
public static class TestEmails
{
    private static int _counter;

    public static IncomingEmail New(
        string from = "john@company.com",
        string? fromName = "John Doe",
        string subject = "Unable to post SAP invoice",
        string? htmlBody = "<p>The invoice cannot be posted.</p>",
        string? inReplyTo = null,
        string[]? references = null,
        string[]? cc = null,
        string? conversationId = null,
        string? internetMessageId = null,
        string? providerMessageId = null,
        Dictionary<string, string>? headers = null)
    {
        var n = Interlocked.Increment(ref _counter);
        return new IncomingEmail
        {
            ProviderMessageId = providerMessageId ?? $"graph-msg-{n}-{Guid.NewGuid():N}",
            InternetMessageId = internetMessageId ?? $"<msg-{n}-{Guid.NewGuid():N}@company.com>",
            ConversationId = conversationId,
            From = new EmailAddress(from, fromName),
            To = [new EmailAddress("support@company.com", "Support")],
            Cc = (cc ?? []).Select(a => new EmailAddress(a)).ToList(),
            Subject = subject,
            HtmlBody = htmlBody,
            InReplyTo = inReplyTo,
            References = references ?? [],
            ReceivedAtUtc = DateTimeOffset.UtcNow,
            Headers = headers ?? new Dictionary<string, string>(),
        };
    }
}
