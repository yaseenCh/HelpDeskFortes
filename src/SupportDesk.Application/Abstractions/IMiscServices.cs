using SupportDesk.Domain;

namespace SupportDesk.Application.Abstractions;

/// <summary>Generates concurrency-safe sequential ticket numbers (SUP-2026-000001).</summary>
public interface ITicketNumberGenerator
{
    Task<string> NextAsync(CancellationToken ct);
}

/// <summary>Sanitizes untrusted email HTML before storage/rendering.</summary>
public interface IHtmlSanitizerService
{
    string Sanitize(string html);
}

/// <summary>Enqueues durable background jobs (PostgreSQL-backed, survive restarts).</summary>
public interface IBackgroundJobService
{
    Task EnqueueAsync(string jobType, object? payload, string? dedupKey = null, TimeSpan? delay = null, CancellationToken ct = default);
}

public sealed record ClassificationResult(Guid? TeamId, TicketPriority? Priority, string? MatchedRuleName);

/// <summary>Classifies an incoming request onto a team/priority. The MVP implementation
/// is rule-based; an AI-based implementation can be swapped in later.</summary>
public interface ITicketClassificationService
{
    Task<ClassificationResult> ClassifyAsync(EmailClassificationInput input, CancellationToken ct);
}

public sealed record EmailClassificationInput(
    string SenderEmail,
    string? RecipientEmail,
    string? Subject,
    string? Body);

/// <summary>Manages Microsoft Graph change-notification subscriptions for a mailbox.</summary>
public interface IGraphSubscriptionManager
{
    Task<GraphSubscriptionInfo> CreateAsync(string mailboxAddress, string clientState, CancellationToken ct);
    Task<GraphSubscriptionInfo> RenewAsync(string subscriptionId, CancellationToken ct);
    Task DeleteAsync(string subscriptionId, CancellationToken ct);
}

public sealed record GraphSubscriptionInfo(string SubscriptionId, DateTimeOffset ExpiresAtUtc);
