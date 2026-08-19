using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Entities;

public class Ticket : AuditableEntity
{
    /// <summary>Human-readable ticket number, e.g. SUP-2026-000001. Unique.</summary>
    public required string TicketNumber { get; set; }

    public required string Subject { get; set; }
    public TicketStatus Status { get; set; } = TicketStatus.New;
    public TicketPriority Priority { get; set; } = TicketPriority.Normal;

    public required string RequesterEmail { get; set; }
    public string? RequesterName { get; set; }

    public Guid? SupportTeamId { get; set; }
    public SupportTeam? SupportTeam { get; set; }

    public Guid? AssignedToUserId { get; set; }
    public User? AssignedToUser { get; set; }

    /// <summary>Mailbox this ticket's conversation belongs to.</summary>
    public Guid? MailboxId { get; set; }
    public EmailMailbox? Mailbox { get; set; }

    public DateTimeOffset? FirstResponseAtUtc { get; set; }
    public DateTimeOffset? ResolvedAtUtc { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public DateTimeOffset LastCustomerActivityAtUtc { get; set; }
    public DateTimeOffset LastActivityAtUtc { get; set; }

    /// <summary>Set when this ticket was created as a follow-up of a closed ticket.</summary>
    public Guid? PreviousTicketId { get; set; }
    public Ticket? PreviousTicket { get; set; }

    /// <summary>How many times the ticket went from Resolved/Closed back to Open.</summary>
    public int ReopenCount { get; set; }

    /// <summary>PostgreSQL xmin-backed optimistic concurrency token.</summary>
    public uint RowVersion { get; set; }

    public TicketSla? Sla { get; set; }
    public ICollection<TicketMessage> Messages { get; set; } = new List<TicketMessage>();
    public ICollection<TicketParticipant> Participants { get; set; } = new List<TicketParticipant>();
    public ICollection<TicketAttachment> Attachments { get; set; } = new List<TicketAttachment>();
    public ICollection<TicketStatusHistory> StatusHistory { get; set; } = new List<TicketStatusHistory>();
    public ICollection<TicketAssignmentHistory> AssignmentHistory { get; set; } = new List<TicketAssignmentHistory>();
    public ICollection<TicketPriorityHistory> PriorityHistory { get; set; } = new List<TicketPriorityHistory>();
    public ICollection<TicketTag> Tags { get; set; } = new List<TicketTag>();
}

/// <summary>Per-ticket SLA tracking snapshot (1:1 with Ticket).</summary>
public class TicketSla : Entity
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }

    public Guid? SlaPolicyId { get; set; }
    public SlaPolicy? SlaPolicy { get; set; }

    public DateTimeOffset? FirstResponseDueAtUtc { get; set; }
    public DateTimeOffset? FirstResponseAtUtc { get; set; }
    public DateTimeOffset? ResolutionDueAtUtc { get; set; }
    public DateTimeOffset? ResolvedAtUtc { get; set; }
    public bool FirstResponseBreached { get; set; }
    public bool ResolutionBreached { get; set; }

    /// <summary>When the ticket entered Pending Customer (SLA clock paused), null when not paused.</summary>
    public DateTimeOffset? PausedAtUtc { get; set; }

    /// <summary>Total minutes the SLA clock has been paused (Pending Customer).</summary>
    public double TotalPausedMinutes { get; set; }
}
