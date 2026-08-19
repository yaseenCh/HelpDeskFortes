using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Entities;

public class TicketStatusHistory : Entity
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public TicketStatus FromStatus { get; set; }
    public TicketStatus ToStatus { get; set; }
    public DateTimeOffset ChangedAtUtc { get; set; }
    public string? ChangedBy { get; set; }
    public string? Reason { get; set; }
}

public class TicketAssignmentHistory : Entity
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public Guid? FromUserId { get; set; }
    public Guid? ToUserId { get; set; }
    public Guid? FromTeamId { get; set; }
    public Guid? ToTeamId { get; set; }
    public DateTimeOffset ChangedAtUtc { get; set; }
    public string? ChangedBy { get; set; }
    public string? Reason { get; set; }
}

public class TicketPriorityHistory : Entity
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public TicketPriority FromPriority { get; set; }
    public TicketPriority ToPriority { get; set; }
    public DateTimeOffset ChangedAtUtc { get; set; }
    public string? ChangedBy { get; set; }
}

public class Tag : AuditableEntity
{
    public required string Name { get; set; }
    public string? Color { get; set; }
}

public class TicketTag
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public Guid TagId { get; set; }
    public Tag? Tag { get; set; }
}
