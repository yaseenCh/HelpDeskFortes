using Microsoft.Extensions.Options;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Options;

namespace SupportDesk.Infrastructure.Graph;

/// <summary>Creates/renews/deletes Microsoft Graph change-notification subscriptions
/// for new inbox messages. Graph limits mailbox subscriptions to ~3 days, so the
/// worker renews them ahead of expiry.</summary>
public class GraphSubscriptionManager : IGraphSubscriptionManager
{
    private static readonly TimeSpan SubscriptionLifetime = TimeSpan.FromMinutes(4200); // just under Graph's ~3-day cap

    private readonly GraphApiClient _client;
    private readonly MicrosoftGraphOptions _options;

    public GraphSubscriptionManager(GraphApiClient client, IOptions<MicrosoftGraphOptions> options)
    {
        _client = client;
        _options = options.Value;
    }

    public async Task<GraphSubscriptionInfo> CreateAsync(string mailboxAddress, string clientState, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.NotificationUrl))
        {
            throw new InvalidOperationException("MicrosoftGraph:NotificationUrl must be configured for webhook mode.");
        }

        var payload = new
        {
            changeType = "created",
            notificationUrl = _options.NotificationUrl,
            resource = $"/users/{mailboxAddress}/mailFolders('inbox')/messages",
            expirationDateTime = DateTimeOffset.UtcNow.Add(SubscriptionLifetime).ToString("O"),
            clientState,
        };

        using var doc = await _client.PostJsonAsync("subscriptions", payload, ct)
            ?? throw new InvalidOperationException("Subscription creation returned no body.");
        var root = doc.RootElement;
        return new GraphSubscriptionInfo(
            root.GetProperty("id").GetString()!,
            DateTimeOffset.Parse(root.GetProperty("expirationDateTime").GetString()!));
    }

    public async Task<GraphSubscriptionInfo> RenewAsync(string subscriptionId, CancellationToken ct)
    {
        var payload = new { expirationDateTime = DateTimeOffset.UtcNow.Add(SubscriptionLifetime).ToString("O") };
        using var doc = await _client.PatchJsonAsync($"subscriptions/{Uri.EscapeDataString(subscriptionId)}", payload, ct)
            ?? throw new InvalidOperationException("Subscription renewal returned no body.");
        var root = doc.RootElement;
        return new GraphSubscriptionInfo(
            subscriptionId,
            DateTimeOffset.Parse(root.GetProperty("expirationDateTime").GetString()!));
    }

    public Task DeleteAsync(string subscriptionId, CancellationToken ct)
        => _client.DeleteAsync($"subscriptions/{Uri.EscapeDataString(subscriptionId)}", ct);
}
