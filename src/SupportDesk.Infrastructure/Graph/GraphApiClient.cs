using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SupportDesk.Application.Options;

namespace SupportDesk.Infrastructure.Graph;

/// <summary>Thin Microsoft Graph REST client with bearer auth, retry with exponential
/// backoff for transient failures, and Retry-After handling for throttling (429).</summary>
public class GraphApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _httpClient;
    private readonly GraphTokenProvider _tokenProvider;
    private readonly MicrosoftGraphOptions _options;
    private readonly ILogger<GraphApiClient> _logger;

    public GraphApiClient(HttpClient httpClient, GraphTokenProvider tokenProvider, IOptions<MicrosoftGraphOptions> options, ILogger<GraphApiClient> logger)
    {
        _httpClient = httpClient;
        _tokenProvider = tokenProvider;
        _options = options.Value;
        _logger = logger;
    }

    public string BaseUrl => _options.BaseUrl.TrimEnd('/');

    public async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Get, Absolute(url)), ct);
        await EnsureSuccessAsync(response, ct);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }

    public async Task<byte[]> GetBytesAsync(string url, CancellationToken ct)
    {
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Get, Absolute(url)), ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task<JsonDocument?> PostJsonAsync(string url, object? body, CancellationToken ct)
    {
        using var response = await SendWithRetryAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Absolute(url));
            if (body is not null)
            {
                request.Content = JsonContent.Create(body, options: JsonOptions);
            }

            return request;
        }, ct);
        await EnsureSuccessAsync(response, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
    }

    public async Task<JsonDocument?> PatchJsonAsync(string url, object body, CancellationToken ct)
    {
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Patch, Absolute(url))
        {
            Content = JsonContent.Create(body, options: JsonOptions),
        }, ct);
        await EnsureSuccessAsync(response, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text);
    }

    public async Task DeleteAsync(string url, CancellationToken ct)
    {
        using var response = await SendWithRetryAsync(() => new HttpRequestMessage(HttpMethod.Delete, Absolute(url)), ct);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureSuccessAsync(response, ct);
        }
    }

    private string Absolute(string url)
        => url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : $"{BaseUrl}/{url.TrimStart('/')}";

    private async Task<HttpResponseMessage> SendWithRetryAsync(Func<HttpRequestMessage> requestFactory, CancellationToken ct)
    {
        const int maxAttempts = 4;
        HttpResponseMessage? response = null;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using var request = requestFactory();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _tokenProvider.GetTokenAsync(ct));
            try
            {
                response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (HttpRequestException ex) when (attempt < maxAttempts)
            {
                _logger.LogWarning(ex, "Graph request failed (attempt {Attempt}), retrying", attempt);
                await Task.Delay(Backoff(attempt), ct);
                continue;
            }

            if ((response.StatusCode == HttpStatusCode.TooManyRequests ||
                 response.StatusCode >= HttpStatusCode.InternalServerError) && attempt < maxAttempts)
            {
                var delay = response.Headers.RetryAfter?.Delta ?? Backoff(attempt);
                _logger.LogWarning("Graph returned {StatusCode} (attempt {Attempt}); retrying in {Delay}", (int)response.StatusCode, attempt, delay);
                response.Dispose();
                await Task.Delay(delay, ct);
                continue;
            }

            return response;
        }

        return response!;
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Pow(2, attempt));

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(ct);
        throw new GraphApiException(response.StatusCode, body.Length > 1000 ? body[..1000] : body);
    }
}

public sealed class GraphApiException : Exception
{
    public HttpStatusCode StatusCode { get; }

    public GraphApiException(HttpStatusCode statusCode, string body)
        : base($"Microsoft Graph request failed with {(int)statusCode}: {body}")
    {
        StatusCode = statusCode;
    }
}
