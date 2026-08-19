using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Entities;

/// <summary>Signed, expiring token allowing an external requester to perform exactly
/// one action (e.g. mark a ticket resolved) without authentication.</summary>
public class SecureActionToken : Entity
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }

    public SecureActionType Action { get; set; }

    /// <summary>SHA-256 hash of the token value. The raw token is never stored.</summary>
    public required string TokenHash { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? UsedAtUtc { get; set; }
}

public class AuditLog : Entity
{
    public required string Actor { get; set; }
    public required string Action { get; set; }
    public required string Entity { get; set; }
    public string? EntityId { get; set; }
    public DateTimeOffset TimestampUtc { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public string? TraceId { get; set; }
}

/// <summary>Durable, PostgreSQL-backed background job. Survives restarts; retried
/// with exponential backoff by the worker.</summary>
public class BackgroundJob : Entity
{
    public required string JobType { get; set; }
    public string? PayloadJson { get; set; }
    public BackgroundJobStatus Status { get; set; } = BackgroundJobStatus.Pending;
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 8;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset RunAtUtc { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public string? LastError { get; set; }

    /// <summary>Optional idempotency key: at most one pending job per key.</summary>
    public string? DedupKey { get; set; }
}

public class SystemSetting : AuditableEntity
{
    public required string Key { get; set; }
    public required string Value { get; set; }
    public string? Description { get; set; }
}

/// <summary>Well-known system setting keys.</summary>
public static class SystemSettingKeys
{
    public const string AutoCloseResolvedAfterDays = "AutoCloseResolvedAfterDays";
    public const string ReopenClosedTicketOnCustomerReply = "ReopenClosedTicketOnCustomerReply";
    public const string SendAutomaticAcknowledgement = "SendAutomaticAcknowledgement";
    public const string PauseSlaWhenPendingCustomer = "PauseSlaWhenPendingCustomer";
    public const string TicketPrefix = "TicketPrefix";
}
