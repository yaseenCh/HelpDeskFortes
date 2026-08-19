using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Entities;

/// <summary>SLA policy matched by team and/or priority. More specific policies
/// (team + priority) win over generic ones (priority only, team only, global).</summary>
public class SlaPolicy : AuditableEntity, ISoftDeletable
{
    public required string Name { get; set; }
    public bool Enabled { get; set; } = true;

    public Guid? SupportTeamId { get; set; }
    public SupportTeam? SupportTeam { get; set; }

    public TicketPriority? Priority { get; set; }

    /// <summary>First response target in business minutes.</summary>
    public int FirstResponseMinutes { get; set; }

    /// <summary>Resolution target in business minutes.</summary>
    public int ResolutionMinutes { get; set; }

    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }
}

public class BusinessCalendar : AuditableEntity
{
    public required string Name { get; set; }

    /// <summary>IANA timezone id, e.g. "Asia/Dubai".</summary>
    public required string TimezoneId { get; set; }

    public bool IsDefault { get; set; }

    public ICollection<BusinessHours> Hours { get; set; } = new List<BusinessHours>();
    public ICollection<BusinessHoliday> Holidays { get; set; } = new List<BusinessHoliday>();
}

public class BusinessHours : Entity
{
    public Guid BusinessCalendarId { get; set; }
    public BusinessCalendar? BusinessCalendar { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
}

public class BusinessHoliday : Entity
{
    public Guid BusinessCalendarId { get; set; }
    public BusinessCalendar? BusinessCalendar { get; set; }
    public DateOnly Date { get; set; }
    public required string Name { get; set; }
}
