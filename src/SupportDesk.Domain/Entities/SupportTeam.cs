using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Entities;

public class SupportTeam : AuditableEntity, ISoftDeletable
{
    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>Mailbox used for outgoing mail of this team; falls back to the default mailbox when null.</summary>
    public Guid? MailboxId { get; set; }
    public EmailMailbox? Mailbox { get; set; }

    /// <summary>Business calendar used for SLA calculations; falls back to the default calendar when null.</summary>
    public Guid? BusinessCalendarId { get; set; }
    public BusinessCalendar? BusinessCalendar { get; set; }

    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }

    public ICollection<SupportTeamMember> Members { get; set; } = new List<SupportTeamMember>();
}

public class SupportTeamMember
{
    public Guid SupportTeamId { get; set; }
    public SupportTeam? SupportTeam { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public DateTimeOffset AddedAtUtc { get; set; }
    public string? AddedBy { get; set; }
}
