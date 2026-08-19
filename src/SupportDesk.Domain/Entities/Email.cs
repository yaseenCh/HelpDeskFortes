using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Entities;

/// <summary>Microsoft 365 shared mailbox monitored/used by SupportDesk.</summary>
public class EmailMailbox : AuditableEntity, ISoftDeletable
{
    /// <summary>SMTP address, e.g. support@company.com.</summary>
    public required string Address { get; set; }
    public required string DisplayName { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDefault { get; set; }

    public DateTimeOffset? LastSyncAtUtc { get; set; }
    public DateTimeOffset? LastIncomingEmailAtUtc { get; set; }
    public DateTimeOffset? LastOutgoingEmailAtUtc { get; set; }

    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }
}

/// <summary>Microsoft Graph change notification subscription state.</summary>
public class EmailSubscription : AuditableEntity
{
    public Guid MailboxId { get; set; }
    public EmailMailbox? Mailbox { get; set; }

    public required string GraphSubscriptionId { get; set; }

    /// <summary>Secret validated against notifications to prove authenticity.</summary>
    public required string ClientState { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? LastRenewedAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Persisted incremental (delta) sync state per mailbox folder.</summary>
public class EmailSyncState : AuditableEntity
{
    public Guid MailboxId { get; set; }
    public EmailMailbox? Mailbox { get; set; }
    public required string FolderName { get; set; }
    public string? DeltaLink { get; set; }
    public DateTimeOffset? LastSyncAtUtc { get; set; }
}

/// <summary>One row per processed (or attempted) incoming email. Provides idempotency
/// and admin visibility of failures.</summary>
public class EmailProcessingLog : Entity
{
    public Guid MailboxId { get; set; }
    public EmailMailbox? Mailbox { get; set; }

    public required string GraphMessageId { get; set; }
    public string? InternetMessageId { get; set; }
    public string? Subject { get; set; }
    public string? FromEmail { get; set; }

    public EmailProcessingStatus Status { get; set; }
    public int AttemptCount { get; set; }
    public string? Error { get; set; }

    public Guid? TicketId { get; set; }
    public Guid? TicketMessageId { get; set; }

    public DateTimeOffset FirstSeenAtUtc { get; set; }
    public DateTimeOffset? ProcessedAtUtc { get; set; }
    public DateTimeOffset? NextRetryAtUtc { get; set; }
}

public class EmailTemplate : AuditableEntity
{
    /// <summary>Stable key, e.g. "Acknowledgement", "ResolvedNotification".</summary>
    public required string Key { get; set; }
    public required string Name { get; set; }
    public required string SubjectTemplate { get; set; }
    public required string BodyTemplate { get; set; }
    public bool Enabled { get; set; } = true;
}
