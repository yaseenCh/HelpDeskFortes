using Microsoft.EntityFrameworkCore;
using SupportDesk.Application.Abstractions;
using SupportDesk.Domain;

namespace SupportDesk.Application.Services;

public sealed record DashboardFilter(
    DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc,
    Guid? TeamId,
    Guid? ConsultantId,
    TicketPriority? Priority,
    TicketStatus? Status);

public sealed record DashboardData(
    int NewCount,
    int OpenCount,
    int PendingCount,
    int ResolvedCount,
    int ClosedCount,
    int UnassignedCount,
    int SlaAtRiskCount,
    int SlaBreachedCount,
    double? AvgFirstResponseMinutes,
    double? MedianFirstResponseMinutes,
    double? AvgResolutionMinutes,
    double? MedianResolutionMinutes,
    double SlaCompliancePercent,
    double ReopenRatePercent,
    int BacklogCount,
    double? AvgTicketAgeDays,
    IReadOnlyList<DateCount> CreatedOverTime,
    IReadOnlyList<DateCount> ResolvedOverTime,
    IReadOnlyList<LabelCount> ByStatus,
    IReadOnlyList<LabelCount> ByTeam,
    IReadOnlyList<LabelCount> ByConsultant,
    IReadOnlyList<LabelCount> ByPriority);

public sealed record DateCount(DateOnly Date, int Count);
public sealed record LabelCount(string Label, int Count);

public class DashboardService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly TicketAuthorizationService _authorization;

    public DashboardService(IApplicationDbContext db, IClock clock, TicketAuthorizationService authorization)
    {
        _db = db;
        _clock = clock;
        _authorization = authorization;
    }

    public async Task<DashboardData> GetAsync(DashboardFilter filter, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var baseQuery = await _authorization.ApplyVisibilityAsync(_db.Tickets.AsNoTracking(), ct);

        if (filter.TeamId is not null)
        {
            baseQuery = baseQuery.Where(t => t.SupportTeamId == filter.TeamId);
        }

        if (filter.ConsultantId is not null)
        {
            baseQuery = baseQuery.Where(t => t.AssignedToUserId == filter.ConsultantId);
        }

        if (filter.Priority is not null)
        {
            baseQuery = baseQuery.Where(t => t.Priority == filter.Priority);
        }

        if (filter.Status is not null)
        {
            baseQuery = baseQuery.Where(t => t.Status == filter.Status);
        }

        // Period-scoped query for trend/KPI numbers; the card counts reflect current state.
        var periodQuery = baseQuery;
        if (filter.FromUtc is not null)
        {
            periodQuery = periodQuery.Where(t => t.CreatedAtUtc >= filter.FromUtc);
        }

        if (filter.ToUtc is not null)
        {
            periodQuery = periodQuery.Where(t => t.CreatedAtUtc <= filter.ToUtc);
        }

        var statusCounts = await baseQuery
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        int CountOf(TicketStatus s) => statusCounts.FirstOrDefault(x => x.Status == s)?.Count ?? 0;

        var unassigned = await baseQuery.CountAsync(t => t.AssignedToUserId == null && t.Status != TicketStatus.Closed, ct);
        var breached = await baseQuery.CountAsync(t =>
            t.Status != TicketStatus.Closed && t.Sla != null && (t.Sla.FirstResponseBreached || t.Sla.ResolutionBreached), ct);
        var atRiskHorizon = now.AddHours(4);
        var atRisk = await baseQuery.CountAsync(t =>
            t.Status != TicketStatus.Closed && t.Sla != null &&
            !t.Sla.FirstResponseBreached && !t.Sla.ResolutionBreached &&
            ((t.Sla.FirstResponseAtUtc == null && t.Sla.FirstResponseDueAtUtc != null && t.Sla.FirstResponseDueAtUtc < atRiskHorizon) ||
             (t.Sla.ResolvedAtUtc == null && t.Sla.ResolutionDueAtUtc != null && t.Sla.ResolutionDueAtUtc < atRiskHorizon)), ct);

        var responseTimes = await periodQuery
            .Where(t => t.FirstResponseAtUtc != null)
            .Select(t => new { t.CreatedAtUtc, ResponseAt = t.FirstResponseAtUtc!.Value })
            .ToListAsync(ct);
        var firstResponseMinutes = responseTimes
            .Select(x => (x.ResponseAt - x.CreatedAtUtc).TotalMinutes)
            .Where(m => m >= 0)
            .OrderBy(m => m)
            .ToList();

        var resolutionTimes = await periodQuery
            .Where(t => t.ResolvedAtUtc != null)
            .Select(t => new { t.CreatedAtUtc, ResolvedAt = t.ResolvedAtUtc!.Value })
            .ToListAsync(ct);
        var resolutionMinutes = resolutionTimes
            .Select(x => (x.ResolvedAt - x.CreatedAtUtc).TotalMinutes)
            .Where(m => m >= 0)
            .OrderBy(m => m)
            .ToList();

        var slaTotal = await periodQuery.CountAsync(t => t.Sla != null && (t.Sla.FirstResponseDueAtUtc != null || t.Sla.ResolutionDueAtUtc != null), ct);
        var slaBreachedPeriod = await periodQuery.CountAsync(t => t.Sla != null && (t.Sla.FirstResponseBreached || t.Sla.ResolutionBreached), ct);

        var totalPeriod = await periodQuery.CountAsync(ct);
        var reopened = await periodQuery.CountAsync(t => t.ReopenCount > 0, ct);

        var openBacklog = await baseQuery
            .Where(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Resolved)
            .Select(t => t.CreatedAtUtc)
            .ToListAsync(ct);

        var since = filter.FromUtc ?? now.AddDays(-30);
        var until = filter.ToUtc ?? now;
        var createdOverTime = (await baseQuery
                .Where(t => t.CreatedAtUtc >= since && t.CreatedAtUtc <= until)
                .Select(t => t.CreatedAtUtc)
                .ToListAsync(ct))
            .GroupBy(d => DateOnly.FromDateTime(d.UtcDateTime))
            .Select(g => new DateCount(g.Key, g.Count()))
            .OrderBy(x => x.Date)
            .ToList();
        var resolvedOverTime = (await baseQuery
                .Where(t => t.ResolvedAtUtc != null && t.ResolvedAtUtc >= since && t.ResolvedAtUtc <= until)
                .Select(t => t.ResolvedAtUtc!.Value)
                .ToListAsync(ct))
            .GroupBy(d => DateOnly.FromDateTime(d.UtcDateTime))
            .Select(g => new DateCount(g.Key, g.Count()))
            .OrderBy(x => x.Date)
            .ToList();

        var byTeam = await baseQuery
            .Where(t => t.Status != TicketStatus.Closed)
            .GroupBy(t => t.SupportTeam != null ? t.SupportTeam.Name : "Unrouted")
            .Select(g => new LabelCount(g.Key, g.Count()))
            .ToListAsync(ct);
        var byConsultant = await baseQuery
            .Where(t => t.Status != TicketStatus.Closed)
            .GroupBy(t => t.AssignedToUser != null ? t.AssignedToUser.DisplayName : "Unassigned")
            .Select(g => new LabelCount(g.Key, g.Count()))
            .ToListAsync(ct);
        var byPriority = await baseQuery
            .Where(t => t.Status != TicketStatus.Closed)
            .GroupBy(t => t.Priority)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(ct);

        return new DashboardData(
            CountOf(TicketStatus.New),
            CountOf(TicketStatus.Open),
            CountOf(TicketStatus.PendingCustomer) + CountOf(TicketStatus.PendingInternal),
            CountOf(TicketStatus.Resolved),
            CountOf(TicketStatus.Closed),
            unassigned,
            atRisk,
            breached,
            Average(firstResponseMinutes),
            Median(firstResponseMinutes),
            Average(resolutionMinutes),
            Median(resolutionMinutes),
            slaTotal == 0 ? 100 : Math.Round(100.0 * (slaTotal - slaBreachedPeriod) / slaTotal, 1),
            totalPeriod == 0 ? 0 : Math.Round(100.0 * reopened / totalPeriod, 1),
            openBacklog.Count,
            openBacklog.Count == 0 ? null : Math.Round(openBacklog.Average(c => (now - c).TotalDays), 1),
            createdOverTime,
            resolvedOverTime,
            statusCounts.Select(s => new LabelCount(s.Status.ToString(), s.Count)).ToList(),
            byTeam,
            byConsultant,
            byPriority.Select(p => new LabelCount(p.Key.ToString(), p.Count)).ToList());
    }

    private static double? Average(IReadOnlyList<double> values)
        => values.Count == 0 ? null : Math.Round(values.Average(), 1);

    private static double? Median(IReadOnlyList<double> sorted)
    {
        if (sorted.Count == 0)
        {
            return null;
        }

        var mid = sorted.Count / 2;
        return Math.Round(sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0, 1);
    }
}
