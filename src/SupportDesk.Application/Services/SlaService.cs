using Microsoft.EntityFrameworkCore;
using SupportDesk.Application.Abstractions;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;
using SupportDesk.Domain.Services;

namespace SupportDesk.Application.Services;

/// <summary>SLA policy resolution, due-date calculation, pause/resume and breach detection.
/// All calculations run in business time from the ticket team's calendar.</summary>
public class SlaService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly SettingsService _settings;
    private readonly AuditService _audit;

    public SlaService(IApplicationDbContext db, IClock clock, SettingsService settings, AuditService audit)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
        _audit = audit;
    }

    /// <summary>Most specific enabled policy wins: team+priority, then priority, then team, then global.</summary>
    public async Task<SlaPolicy?> ResolvePolicyAsync(Guid? teamId, TicketPriority priority, CancellationToken ct)
    {
        var policies = await _db.SlaPolicies.AsNoTracking()
            .Where(p => p.Enabled && !p.IsDeleted)
            .ToListAsync(ct);

        return policies
            .Where(p => (p.SupportTeamId is null || p.SupportTeamId == teamId) &&
                        (p.Priority is null || p.Priority == priority))
            .OrderByDescending(p => (p.SupportTeamId is not null ? 2 : 0) + (p.Priority is not null ? 1 : 0))
            .FirstOrDefault();
    }

    public async Task<BusinessSchedule> GetScheduleAsync(Guid? teamId, CancellationToken ct)
    {
        Guid? calendarId = null;
        if (teamId is not null)
        {
            calendarId = await _db.SupportTeams.AsNoTracking()
                .Where(t => t.Id == teamId)
                .Select(t => t.BusinessCalendarId)
                .FirstOrDefaultAsync(ct);
        }

        var calendar = await _db.BusinessCalendars.AsNoTracking()
            .Include(c => c.Hours)
            .Include(c => c.Holidays)
            .Where(c => calendarId != null ? c.Id == calendarId : c.IsDefault)
            .FirstOrDefaultAsync(ct);

        if (calendar is null || calendar.Hours.Count == 0)
        {
            return BusinessSchedule.TwentyFourSeven;
        }

        return BusinessSchedule.Create(
            calendar.TimezoneId,
            calendar.Hours.Select(h => (h.DayOfWeek, h.StartTime, h.EndTime)),
            calendar.Holidays.Select(h => h.Date));
    }

    /// <summary>Applies (or re-applies) the matching SLA policy to a ticket, computing due dates
    /// from the ticket creation time. Caller owns SaveChanges.</summary>
    public async Task ApplySlaAsync(Ticket ticket, CancellationToken ct)
    {
        var policy = await ResolvePolicyAsync(ticket.SupportTeamId, ticket.Priority, ct);
        if (ticket.Sla is null)
        {
            ticket.Sla = new TicketSla { TicketId = ticket.Id };
            // Explicit Add: a new child attached to a tracked parent would otherwise be
            // classified Modified because its GUID key is client-generated.
            _db.TicketSlas.Add(ticket.Sla);
        }

        var sla = ticket.Sla;
        sla.SlaPolicyId = policy?.Id;

        if (policy is null)
        {
            sla.FirstResponseDueAtUtc = null;
            sla.ResolutionDueAtUtc = null;
            return;
        }

        var schedule = await GetScheduleAsync(ticket.SupportTeamId, ct);
        var anchor = ticket.CreatedAtUtc == default ? _clock.UtcNow : ticket.CreatedAtUtc;

        if (sla.FirstResponseAtUtc is null)
        {
            sla.FirstResponseDueAtUtc = BusinessHoursCalculator.AddBusinessMinutes(schedule, anchor, policy.FirstResponseMinutes);
        }

        if (sla.ResolvedAtUtc is null)
        {
            var due = BusinessHoursCalculator.AddBusinessMinutes(schedule, anchor, policy.ResolutionMinutes);
            if (sla.TotalPausedMinutes > 0)
            {
                due = BusinessHoursCalculator.AddBusinessMinutes(schedule, due, sla.TotalPausedMinutes);
            }

            sla.ResolutionDueAtUtc = due;
        }

        _audit.Log(AuditActions.SlaAssigned, nameof(Ticket), ticket.Id.ToString(), newValue: policy.Name);
    }

    /// <summary>Records the first outbound consultant response.</summary>
    public void RecordFirstResponse(Ticket ticket)
    {
        var now = _clock.UtcNow;
        ticket.FirstResponseAtUtc ??= now;
        if (ticket.Sla is not null && ticket.Sla.FirstResponseAtUtc is null)
        {
            ticket.Sla.FirstResponseAtUtc = now;
            if (ticket.Sla.FirstResponseDueAtUtc is not null && now > ticket.Sla.FirstResponseDueAtUtc)
            {
                ticket.Sla.FirstResponseBreached = true;
            }
        }
    }

    /// <summary>Called on status transitions to pause/resume the resolution SLA clock
    /// while a ticket waits on the customer.</summary>
    public async Task HandleStatusChangeAsync(Ticket ticket, TicketStatus from, TicketStatus to, CancellationToken ct)
    {
        var sla = ticket.Sla;
        if (sla is null)
        {
            return;
        }

        var now = _clock.UtcNow;
        var pauseEnabled = await _settings.GetPauseSlaWhenPendingCustomerAsync(ct);

        if (pauseEnabled && to == TicketStatus.PendingCustomer && sla.PausedAtUtc is null)
        {
            sla.PausedAtUtc = now;
        }
        else if (from == TicketStatus.PendingCustomer && sla.PausedAtUtc is not null)
        {
            var schedule = await GetScheduleAsync(ticket.SupportTeamId, ct);
            var pausedBusinessMinutes = BusinessHoursCalculator.BusinessMinutesBetween(schedule, sla.PausedAtUtc.Value, now);
            sla.TotalPausedMinutes += pausedBusinessMinutes;
            sla.PausedAtUtc = null;
            if (sla.ResolutionDueAtUtc is not null && pausedBusinessMinutes > 0)
            {
                sla.ResolutionDueAtUtc = BusinessHoursCalculator.AddBusinessMinutes(schedule, sla.ResolutionDueAtUtc.Value, pausedBusinessMinutes);
            }
        }

        if (to == TicketStatus.Resolved)
        {
            sla.ResolvedAtUtc ??= now;
            if (sla.ResolutionDueAtUtc is not null && now > sla.ResolutionDueAtUtc && sla.PausedAtUtc is null)
            {
                sla.ResolutionBreached = true;
            }
        }
        else if (from is TicketStatus.Resolved or TicketStatus.Closed && to == TicketStatus.Open)
        {
            // Reopen: the resolution clock runs again.
            sla.ResolvedAtUtc = null;
        }
    }

    /// <summary>Marks overdue SLAs breached. Invoked periodically by the worker. Returns affected ticket ids.</summary>
    public async Task<IReadOnlyList<Guid>> CheckBreachesAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var breached = new List<Guid>();

        var candidates = await _db.TicketSlas
            .Include(s => s.Ticket)
            .Where(s => s.Ticket!.Status != TicketStatus.Closed &&
                        ((s.FirstResponseAtUtc == null && !s.FirstResponseBreached && s.FirstResponseDueAtUtc != null && s.FirstResponseDueAtUtc < now) ||
                         (s.ResolvedAtUtc == null && !s.ResolutionBreached && s.PausedAtUtc == null && s.ResolutionDueAtUtc != null && s.ResolutionDueAtUtc < now)))
            .ToListAsync(ct);

        foreach (var sla in candidates)
        {
            if (sla.FirstResponseAtUtc is null && !sla.FirstResponseBreached && sla.FirstResponseDueAtUtc < now)
            {
                sla.FirstResponseBreached = true;
                _audit.Log(AuditActions.SlaBreached, nameof(Ticket), sla.TicketId.ToString(), newValue: "FirstResponse");
                breached.Add(sla.TicketId);
            }

            if (sla.ResolvedAtUtc is null && !sla.ResolutionBreached && sla.PausedAtUtc is null && sla.ResolutionDueAtUtc < now)
            {
                sla.ResolutionBreached = true;
                _audit.Log(AuditActions.SlaBreached, nameof(Ticket), sla.TicketId.ToString(), newValue: "Resolution");
                breached.Add(sla.TicketId);
            }
        }

        if (breached.Count > 0)
        {
            await _db.SaveChangesAsync(ct);
        }

        return breached;
    }
}
