using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SupportDesk.Application.Abstractions;
using SupportDesk.Infrastructure.Jobs;

namespace SupportDesk.Web.Api;

/// <summary>Microsoft Graph change-notification webhook. Responds fast: validates
/// clientState, enqueues a durable job per notification and returns 202.
/// Heavy processing happens in the worker.</summary>
public static class WebhookEndpoints
{
    public static void MapGraphWebhook(this WebApplication app)
    {
        app.MapPost("/api/integrations/microsoft-graph/notifications", async (
            HttpContext http,
            IApplicationDbContext db,
            IBackgroundJobService jobs,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("GraphWebhook");

            // Subscription validation handshake: echo the token as text/plain.
            if (http.Request.Query.TryGetValue("validationToken", out var validationToken))
            {
                return Results.Text(validationToken.ToString(), "text/plain");
            }

            using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("value", out var notifications) || notifications.ValueKind != JsonValueKind.Array)
            {
                return Results.Accepted();
            }

            foreach (var notification in notifications.EnumerateArray())
            {
                var subscriptionId = GetString(notification, "subscriptionId");
                var clientState = GetString(notification, "clientState");
                if (subscriptionId is null || clientState is null)
                {
                    continue;
                }

                // clientState proves the notification originates from our subscription.
                var subscription = await db.EmailSubscriptions.AsNoTracking()
                    .FirstOrDefaultAsync(s => s.GraphSubscriptionId == subscriptionId && s.IsActive, ct);
                if (subscription is null || !FixedTimeEquals(subscription.ClientState, clientState))
                {
                    logger.LogWarning("Rejected Graph notification with invalid clientState for subscription {SubscriptionId}", subscriptionId);
                    continue;
                }

                string? messageId = null;
                if (notification.TryGetProperty("resourceData", out var resourceData))
                {
                    messageId = GetString(resourceData, "id");
                }

                messageId ??= ExtractMessageIdFromResource(GetString(notification, "resource"));
                if (messageId is null)
                {
                    continue;
                }

                await jobs.EnqueueAsync(
                    JobTypes.ProcessGraphNotification,
                    new ProcessGraphNotificationPayload(subscription.MailboxId, messageId),
                    dedupKey: $"graph-msg:{subscription.MailboxId}:{messageId}",
                    ct: ct);
            }

            return Results.Accepted();
        }).AllowAnonymous().RequireRateLimiting("webhook");
    }

    private static string? GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static string? ExtractMessageIdFromResource(string? resource)
    {
        if (resource is null)
        {
            return null;
        }

        var marker = resource.LastIndexOf("/Messages/", StringComparison.OrdinalIgnoreCase);
        if (marker < 0)
        {
            return null;
        }

        var id = resource[(marker + "/Messages/".Length)..].Trim('/', '\'', '(', ')');
        return id.Length == 0 ? null : id;
    }

    private static bool FixedTimeEquals(string a, string b)
        => System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(a),
            System.Text.Encoding.UTF8.GetBytes(b));
}
