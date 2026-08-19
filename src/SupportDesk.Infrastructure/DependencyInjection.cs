using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;
using SupportDesk.Application.Services;
using SupportDesk.Infrastructure.Development;
using SupportDesk.Infrastructure.Graph;
using SupportDesk.Infrastructure.Jobs;
using SupportDesk.Infrastructure.Persistence;
using SupportDesk.Infrastructure.Reporting;
using SupportDesk.Infrastructure.Security;
using SupportDesk.Infrastructure.Storage;

namespace SupportDesk.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddSupportDeskInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment)
    {
        // ----- Options (validated at startup)
        services.AddOptions<DatabaseOptions>().Bind(configuration.GetSection(DatabaseOptions.SectionName));
        services.AddOptions<MicrosoftGraphOptions>().Bind(configuration.GetSection(MicrosoftGraphOptions.SectionName));
        services.AddOptions<MailboxOptions>().Bind(configuration.GetSection(MailboxOptions.SectionName));
        services.AddOptions<EmailProcessingOptions>().Bind(configuration.GetSection(EmailProcessingOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<StorageOptions>().Bind(configuration.GetSection(StorageOptions.SectionName));
        services.AddOptions<TicketOptions>().Bind(configuration.GetSection(TicketOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<SlaOptions>().Bind(configuration.GetSection(SlaOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<SecurityOptions>().Bind(configuration.GetSection(SecurityOptions.SectionName))
            .Validate(o => isDevelopment || !string.IsNullOrWhiteSpace(o.TokenSigningKey),
                "Security:TokenSigningKey must be configured outside development.")
            .ValidateOnStart();
        services.AddOptions<BackgroundJobOptions>().Bind(configuration.GetSection(BackgroundJobOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<AuthOptions>().Bind(configuration.GetSection(AuthOptions.SectionName));

        // Development fallback for the token signing key so `dotnet run` works out of the box.
        services.PostConfigure<SecurityOptions>(o =>
        {
            if (isDevelopment && string.IsNullOrWhiteSpace(o.TokenSigningKey))
            {
                o.TokenSigningKey = "development-only-token-signing-key";
            }

            if (isDevelopment && string.IsNullOrWhiteSpace(o.PublicBaseUrl))
            {
                o.PublicBaseUrl = "https://localhost:7443";
            }
        });

        // ----- Database
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");
        services.AddDbContext<SupportDeskDbContext>(options =>
        {
            options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(3));
            if (isDevelopment)
            {
                options.EnableSensitiveDataLogging(false);
            }
        });
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<SupportDeskDbContext>());
        services.AddScoped<DbInitializer>();
        services.AddScoped<ITicketNumberGenerator, TicketNumberGenerator>();

        // ----- Storage
        var storageProvider = configuration.GetSection(StorageOptions.SectionName)["Provider"] ?? "Local";
        if (string.Equals(storageProvider, "S3", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IFileStorage, S3CompatibleFileStorage>();
        }
        else
        {
            services.AddSingleton<IFileStorage, LocalFileStorage>();
        }

        services.AddSingleton<IMalwareScanner, NoOpMalwareScanner>();

        // ----- Security / reporting / jobs
        services.AddSingleton<IHtmlSanitizerService, HtmlSanitizerService>();
        // PBKDF2 password hashing for local email+password login.
        services.AddSingleton<Microsoft.AspNetCore.Identity.IPasswordHasher<SupportDesk.Domain.Entities.User>,
            Microsoft.AspNetCore.Identity.PasswordHasher<SupportDesk.Domain.Entities.User>>();
        services.AddSingleton<IExcelExporter, ExcelExporter>();
        services.AddScoped<IBackgroundJobService, BackgroundJobService>();

        // ----- Email provider (Microsoft Graph, or an inert development transport when
        // Graph credentials are absent; the health check surfaces the unconfigured state).
        var graphOptions = configuration.GetSection(MicrosoftGraphOptions.SectionName).Get<MicrosoftGraphOptions>() ?? new MicrosoftGraphOptions();
        services.AddHttpClient<GraphTokenProvider>();
        services.AddHttpClient<GraphApiClient>();
        if (graphOptions.IsConfigured)
        {
            services.AddScoped<IEmailProvider, MicrosoftGraphEmailProvider>();
            services.AddScoped<IGraphSubscriptionManager, GraphSubscriptionManager>();
        }
        else
        {
            services.AddSingleton<DevelopmentEmailProvider>();
            services.AddSingleton<IEmailProvider>(sp => sp.GetRequiredService<DevelopmentEmailProvider>());
            services.AddSingleton<IGraphSubscriptionManager, DevelopmentSubscriptionManager>();
        }

        return services;
    }
}
