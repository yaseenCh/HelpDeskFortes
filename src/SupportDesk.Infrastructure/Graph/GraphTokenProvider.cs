using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Options;

namespace SupportDesk.Infrastructure.Graph;

/// <summary>Acquires and caches app-only access tokens via the OAuth 2.0 client
/// credentials flow. No Azure SDK dependency — plain token endpoint requests.</summary>
public class GraphTokenProvider
{
    private readonly HttpClient _httpClient;
    private readonly MicrosoftGraphOptions _options;
    private readonly ILogger<GraphTokenProvider> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private string? _cachedToken;
    private DateTimeOffset _expiresAtUtc;

    public GraphTokenProvider(HttpClient httpClient, IOptions<MicrosoftGraphOptions> options, ILogger<GraphTokenProvider> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (_cachedToken is not null && DateTimeOffset.UtcNow < _expiresAtUtc - TimeSpan.FromMinutes(5))
        {
            return _cachedToken;
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (_cachedToken is not null && DateTimeOffset.UtcNow < _expiresAtUtc - TimeSpan.FromMinutes(5))
            {
                return _cachedToken;
            }

            if (!_options.IsConfigured)
            {
                throw new InvalidOperationException("Microsoft Graph is not configured (TenantId/ClientId/ClientSecret).");
            }

            var endpoint = string.Format(System.Globalization.CultureInfo.InvariantCulture, _options.TokenEndpointTemplate, _options.TenantId);
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = _options.ClientId,
                ["client_secret"] = _options.ClientSecret,
                ["scope"] = "https://graph.microsoft.com/.default",
                ["grant_type"] = "client_credentials",
            });

            using var response = await _httpClient.PostAsync(endpoint, content, ct);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                _logger.LogError("Token request failed with {StatusCode}: {Body}", (int)response.StatusCode, Truncate(body));
                throw new HttpRequestException($"Microsoft identity token request failed with status {(int)response.StatusCode}.");
            }

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(ct)
                ?? throw new InvalidOperationException("Empty token response.");
            _cachedToken = token.AccessToken;
            _expiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(token.ExpiresIn);
            return _cachedToken;
        }
        finally
        {
            _lock.Release();
        }
    }

    private static string Truncate(string value) => value.Length > 500 ? value[..500] : value;

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
