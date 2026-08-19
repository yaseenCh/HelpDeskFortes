using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Common;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Application.Services;

/// <summary>Well-known audit action names.</summary>
public static class AuditActions
{
    public const string TicketCreated = "ticket.created";
    public const string TicketAssigned = "ticket.assigned";
    public const string TicketStatusChanged = "ticket.status_changed";
    public const string TicketPriorityChanged = "ticket.priority_changed";
    public const string OutgoingEmail = "ticket.email_sent";
    public const string InternalNote = "ticket.note_added";
    public const string RoutingApplied = "ticket.routing_applied";
    public const string SlaAssigned = "ticket.sla_assigned";
    public const string SlaBreached = "ticket.sla_breached";
    public const string SettingsChanged = "settings.changed";
    public const string TeamChanged = "team.changed";
    public const string ConsultantChanged = "consultant.changed";
    public const string TicketResolvedByCustomer = "ticket.resolved_by_customer";
    public const string TicketAutoClosed = "ticket.auto_closed";
    public const string TicketReopened = "ticket.reopened";
}

/// <summary>Appends immutable audit entries. Entries are added to the current unit of work;
/// callers own SaveChanges so audit rows commit atomically with the change they describe.</summary>
public class AuditService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;

    public AuditService(IApplicationDbContext db, IClock clock, ICurrentUser currentUser)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
    }

    public void Log(string action, string entity, string? entityId, string? oldValue = null, string? newValue = null)
    {
        _db.AuditLogs.Add(new AuditLog
        {
            Actor = _currentUser.AuditName,
            Action = action,
            Entity = entity,
            EntityId = entityId,
            TimestampUtc = _clock.UtcNow,
            OldValue = oldValue,
            NewValue = newValue,
            TraceId = Activity.Current?.TraceId.ToString(),
        });
    }

    public async Task<PagedResult<AuditLog>> ListAsync(int page, int pageSize, string? entity = null, string? entityId = null, CancellationToken ct = default)
    {
        (page, pageSize) = Paging.Normalize(page, pageSize);
        var query = _db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(entity))
        {
            query = query.Where(a => a.Entity == entity);
        }

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            query = query.Where(a => a.EntityId == entityId);
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(a => a.TimestampUtc)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<AuditLog>(items, total, page, pageSize);
    }
}
