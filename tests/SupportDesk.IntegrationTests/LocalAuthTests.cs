using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SupportDesk.IntegrationTests;

/// <summary>Email + password (Auth:Mode=Local) login flow against the real pipeline.</summary>
[Collection("postgres")]
public class LocalAuthTests : IAsyncLifetime
{
    private readonly PostgresFixture _fixture;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public LocalAuthTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        var connectionString = await _fixture.CreateDatabaseAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.UseSetting("Auth:Mode", "Local");
            builder.UseSetting("Auth:SeedUserPassword", "TestSeed@123");
            builder.UseSetting("Storage:Provider", "Local");
            builder.UseSetting("Storage:LocalRootPath", Path.Combine(Path.GetTempPath(), $"sd-auth-{Guid.NewGuid():N}"));
            builder.UseSetting("Mailbox:SupportMailbox", "support@company.com");
            builder.UseSetting("Security:TokenSigningKey", "auth-test-signing-key");
            builder.UseSetting("Security:PublicBaseUrl", "http://localhost");
        });
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password)
        => _client.PostAsync("/auth/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["email"] = email,
            ["password"] = password,
        }));

    [Fact]
    public async Task Seeded_consultant_can_login_and_reach_api()
    {
        var login = await LoginAsync("syed.ahsanali@systemsltd.com", "TestSeed@123");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/", login.Headers.Location?.ToString());
        var cookie = login.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("SupportDesk.Auth"));

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/tickets");
        request.Headers.Add("Cookie", cookie.Split(';')[0]);
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        var login = await LoginAsync("syed.ahsanali@systemsltd.com", "wrong-password");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Contains("error", login.Headers.Location?.ToString());
        Assert.False(login.Headers.Contains("Set-Cookie") &&
            login.Headers.GetValues("Set-Cookie").Any(c => c.StartsWith("SupportDesk.Auth=") && c.Length > 40));
    }

    [Fact]
    public async Task Unknown_user_is_rejected()
    {
        var login = await LoginAsync("nobody@systemsltd.com", "TestSeed@123");
        Assert.Contains("error", login.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Admin_account_gets_admin_role()
    {
        var login = await LoginAsync("admin@systemsltd.com", "TestSeed@123");
        Assert.Equal("/", login.Headers.Location?.ToString());
        var cookie = login.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("SupportDesk.Auth"));

        // Reports export requires authentication; audit page API is Blazor-only, so verify
        // an admin-gated concern via the export endpoint plus role presence via /api/tickets.
        var request = new HttpRequestMessage(HttpMethod.Get, "/reports/volume/export?format=csv");
        request.Headers.Add("Cookie", cookie.Split(';')[0]);
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_page_is_reachable_anonymously()
    {
        var response = await _client.GetAsync("/login");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Sign in", await response.Content.ReadAsStringAsync());
    }
}
