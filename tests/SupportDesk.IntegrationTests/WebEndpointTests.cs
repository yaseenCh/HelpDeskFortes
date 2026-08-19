using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace SupportDesk.IntegrationTests;

[Collection("postgres")]
public class WebEndpointTests : IAsyncLifetime
{
    private readonly PostgresFixture _fixture;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public WebEndpointTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        var connectionString = await _fixture.CreateDatabaseAsync();
        var storagePath = Path.Combine(Path.GetTempPath(), $"sd-web-{Guid.NewGuid():N}");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.UseSetting("Auth:Mode", "Development");
            builder.UseSetting("Storage:Provider", "Local");
            builder.UseSetting("Storage:LocalRootPath", storagePath);
            builder.UseSetting("Mailbox:SupportMailbox", "support@company.com");
            builder.UseSetting("Security:TokenSigningKey", "web-test-signing-key");
            builder.UseSetting("Security:PublicBaseUrl", "http://localhost");
        });
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Health_endpoints_respond()
    {
        var live = await _client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        var ready = await _client.GetAsync("/health/ready");
        // Degraded still returns 200; the body carries the status.
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task Api_requires_authentication()
    {
        var response = await _client.GetAsync("/api/tickets");
        Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Redirect or HttpStatusCode.Found);
    }

    [Fact]
    public async Task Graph_webhook_echoes_validation_token()
    {
        var response = await _client.PostAsync(
            "/api/integrations/microsoft-graph/notifications?validationToken=abc123", new StringContent(""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("abc123", await response.Content.ReadAsStringAsync());
        Assert.StartsWith("text/plain", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Graph_webhook_rejects_unknown_client_state_silently()
    {
        var payload = """
            {"value":[{"subscriptionId":"unknown-sub","clientState":"bad","resource":"Users/x/Messages/y","resourceData":{"id":"y"}}]}
            """;
        var response = await _client.PostAsync(
            "/api/integrations/microsoft-graph/notifications",
            new StringContent(payload, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task Dev_login_flow_authenticates_and_api_works()
    {
        var login = await _client.PostAsync("/auth/dev-login",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["email"] = "admin@supportdesk.local" }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("SupportDesk.Auth"));

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/tickets");
        request.Headers.Add("Cookie", cookie.Split(';')[0]);
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"success\":true", body);
    }

    [Fact]
    public async Task Invalid_resolve_token_shows_error_page()
    {
        var response = await _client.GetAsync("/tickets/resolve?token=not-a-real-token");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no longer valid", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Security_headers_are_present()
    {
        var response = await _client.GetAsync("/health/live");
        Assert.True(response.Headers.Contains("X-Content-Type-Options"));
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
        Assert.True(response.Headers.Contains("X-Frame-Options"));
    }
}
