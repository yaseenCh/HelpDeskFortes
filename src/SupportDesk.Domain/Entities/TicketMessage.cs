using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Entities;

/// <summary>A single communication on a ticket: incoming email, outgoing email or internal note.
/// Messages are immutable history and are never hard-deleted.</summary>
public class TicketMessage : AuditableEntity
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }

    public MessageDirection Direction { get; set; }

    public required string FromEmail { get; set; }
    public string? FromName { get; set; }

    public string? Subject { get; set; }

    /// <summary>Raw HTML body as received/sent. Never rendered directly.</summary>
    public string? HtmlBody { get; set; }

    /// <summary>Sanitized HTML safe for rendering in the UI.</summary>
    public string? SanitizedHtmlBody { get; set; }

    public string? PlainTextBody { get; set; }

    // Email threading identifiers (RFC 5322)
    public string? InternetMessageId { get; set; }
    public string? InReplyTo { get; set; }
    public string? References { get; set; }

    // Microsoft Graph correlation
    public string? GraphMessageId { get; set; }
    public string? GraphConversationId { get; set; }

    public Guid? MailboxId { get; set; }
    public EmailMailbox? Mailbox { get; set; }

    public DateTimeOffset? SentAtUtc { get; set; }
    public DateTimeOffset? ReceivedAtUtc { get; set; }

    /// <summary>Consultant who sent an outgoing message / authored an internal note.</summary>
    public Guid? SentByConsultantId { get; set; }
    public User? SentByConsultant { get; set; }

    /// <summary>True for automated messages (auto-reply, OOF, bounces) recorded for diagnostics.</summary>
    public bool IsAutomated { get; set; }

    public ICollection<TicketMessageRecipient> Recipients { get; set; } = new List<TicketMessageRecipient>();
    public ICollection<TicketAttachment> Attachments { get; set; } = new List<TicketAttachment>();
}

public class TicketMessageRecipient : Entity
{
    public Guid TicketMessageId { get; set; }
    public TicketMessage? TicketMessage { get; set; }
    public RecipientType Type { get; set; }
    public required string Email { get; set; }
    public string? Name { get; set; }
}

/// <summary>External person involved in a ticket conversation (requester or CC).</summary>
public class TicketParticipant : Entity
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public required string Email { get; set; }
    public string? Name { get; set; }
    public ParticipantRole Role { get; set; }
    public DateTimeOffset AddedAtUtc { get; set; }
}

public class TicketAttachment : AuditableEntity, ISoftDeletable
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public Guid? TicketMessageId { get; set; }
    public TicketMessage? TicketMessage { get; set; }

    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }

    /// <summary>Key in the configured IFileStorage backend. Binary data is never stored in PostgreSQL.</summary>
    public required string StorageKey { get; set; }

    public AttachmentScanStatus ScanStatus { get; set; } = AttachmentScanStatus.NotScanned;

    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }
}
