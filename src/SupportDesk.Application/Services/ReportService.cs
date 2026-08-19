using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SupportDesk.Application.Abstractions;
using SupportDesk.Domain;
using SupportDesk.Domain.Services;

namespace SupportDesk.Application.Services;

public sealed record ReportResult(string Title, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows);

public sealed record ReportFilter(DateTimeOffset? FromUtc, DateTimeOffset? ToUtc, Guid? TeamId, Guid? ConsultantId);

/// <summary>Exports a tabular report to Excel (.xlsx). Implemented in Infrastructure (ClosedXML).</summary>
public interface IExcelExporter
{
    byte[] Export(ReportResult report);
}

public class ReportService
{
    public static readonly IReadOnlyList<(string Key, string Title)> AvailableReports =
    [
        ("volume", "Ticket Volume"),
        ("backlog", "Current Backlog"),
        ("aging", "Ticket Aging"),
        ("by-status", "Tickets by Status"),
        ("by-team", "Tickets by Team"),
        ("by-consultant", "Tickets by Consultant"),
        ("by-priority", "Tickets by Priority"),
        ("first-response", "First Response Time"),
        ("resolution", "Resolution Time"),
        ("sla-compliance", "SLA Compliance"),
        ("sla-breaches", "SLA Breaches"),
        ("reopened", "Reopened Tickets"),
        ("resolved", "Resolved Tickets"),
        ("closed", "Closed Tickets"),
    ];

    private const int MaxRows = 5000;

    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly TicketAuthorizationService _authorization;

    public ReportService(IApplicationDbContext db, IClock clock, TicketAuthorizationService authorization)
    {
        _db = db;
        _clock = clock;
        _authorization = authorization;
    }

    public async Task<ReportResult> RunAsync(string key, ReportFilter filter, CancellationToken ct)
    {
        var query = await _authorization.ApplyVisibilityAsync(_db.Tickets.AsNoTracking(), ct);
        if (filter.TeamId is not null)
        {
            query = query.Where(t => t.SupportTeamId == filter.TeamId);
        }

        if (filter.ConsultantId is not null)
        {
            query = query.Where(t => t.AssignedToUserId == filter.ConsultantId);
        }

        var period = query;
        if (filter.FromUtc is not null)
        {
            period = period.Where(t => t.CreatedAtUtc >= filter.FromUtc);
        }

        if (filter.ToUtc is not null)
        {
            period = period.Where(t => t.CreatedAtUtc <= filter.ToUtc);
        }

        return key switch
        {
            "volume" => await VolumeAsync(period, ct),
            "backlog" => await TicketRowsAsync("Current Backlog",
                query.Where(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Resolved), ct),
            "aging" => await AgingAsync(query, ct),
            "by-status" => await GroupCountAsync("Tickets by Status", period.GroupBy(t => t.Status.ToString()), ct),
            "by-team" => await GroupCountAsync("Tickets by Team", period.GroupBy(t => t.SupportTeam != null ? t.SupportTeam.Name : "Unrouted"), ct),
            "by-consultant" => await GroupCountAsync("Tickets by Consultant", period.GroupBy(t => t.AssignedToUser != null ? t.AssignedToUser.DisplayName : "Unassigned"), ct),
            "by-priority" => await GroupCountAsync("Tickets by Priority", period.GroupBy(t => t.Priority.ToString()), ct),
            "first-response" => await DurationReportAsync("First Response Time", period.Where(t => t.FirstResponseAtUtc != null)
                .Select(t => new DurationRow(t.TicketNumber, t.Subject, t.CreatedAtUtc, t.FirstResponseAtUtc!.Value)), ct),
            "resolution" => await DurationReportAsync("Resolution Time", period.Where(t => t.ResolvedAtUtc != null)
                .Select(t => new DurationRow(t.TicketNumber, t.Subject, t.CreatedAtUtc, t.ResolvedAtUtc!.Value)), ct),
            "sla-compliance" => await SlaComplianceAsync(period, ct),
            "sla-breaches" => await TicketRowsAsync("SLA Breaches",
                period.Where(t => t.Sla != null && (t.Sla.FirstResponseBreached || t.Sla.ResolutionBreached)), ct),
            "reopened" => await TicketRowsAsync("Reopened Tickets", period.Where(t => t.ReopenCount > 0), ct),
            "resolved" => await TicketRowsAsync("Resolved Tickets", period.Where(t => t.Status == TicketStatus.Resolved), ct),
            "closed" => await TicketRowsAsync("Closed Tickets", period.Where(t => t.Status == TicketStatus.Closed), ct),
            _ => throw new ArgumentException($"Unknown report '{key}'.", nameof(key)),
        };
    }

    private sealed record DurationRow(string TicketNumber, string Subject, DateTimeOffset Start, DateTimeOffset End);

    private static async Task<ReportResult> VolumeAsync(IQueryable<Domain.Entities.Ticket> query, CancellationToken ct)
    {
        var rows = (await query
                .Select(t => t.CreatedAtUtc)
                .ToListAsync(ct))
            .GroupBy(d => DateOnly.FromDateTime(d.UtcDateTime))
            .OrderBy(g => g.Key)
            .Select(g => (IReadOnlyList<object?>)[g.Key.ToString("yyyy-MM-dd"), g.Count()])
            .ToList();
        return new ReportResult("Ticket Volume", ["Date", "Tickets Created"], rows);
    }

    private async Task<ReportResult> AgingAsync(IQueryable<Domain.Entities.Ticket> query, CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var open = await query
            .Where(t => t.Status != TicketStatus.Closed && t.Status != TicketStatus.Resolved)
            .Select(t => t.CreatedAtUtc)
            .ToListAsync(ct);
        var buckets = new (string Label, int Min, int Max)[]
        {
            ("0-1 days", 0, 1), ("1-3 days", 1, 3), ("3-7 days", 3, 7), ("7-14 days", 7, 14), ("14-30 days", 14, 30), ("30+ days", 30, int.MaxValue),
        };
        var rows = buckets
            .Select(b => (IReadOnlyList<object?>)[b.Label, open.Count(c =>
            {
                var age = (now - c).TotalDays;
                return age >= b.Min && age < b.Max;
            })])
            .ToList();
        return new ReportResult("Ticket Aging", ["Age", "Open Tickets"], rows);
    }

    private static async Task<ReportResult> GroupCountAsync(string title, IQueryable<IGrouping<string, Domain.Entities.Ticket>> grouping, CancellationToken ct)
    {
        var rows = (await grouping
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync(ct))
            .OrderByDescending(x => x.Count)
            .Select(x => (IReadOnlyList<object?>)[x.Key, x.Count])
            .ToList();
        return new ReportResult(title, ["Group", "Tickets"], rows);
    }

    private static async Task<ReportResult> DurationReportAsync(string title, IQueryable<DurationRow> query, CancellationToken ct)
    {
        var data = await query.Take(MaxRows).ToListAsync(ct);
        var rows = data
            .Select(d => (IReadOnlyList<object?>)[d.TicketNumber, d.Subject, d.Start.UtcDateTime.ToString("u", CultureInfo.InvariantCulture), Math.Round((d.End - d.Start).TotalHours, 2)])
            .ToList();
        return new ReportResult(title, ["Ticket", "Subject", "Created (UTC)", "Hours"], rows);
    }

    private static async Task<ReportResult> SlaComplianceAsync(IQueryable<Domain.Entities.Ticket> query, CancellationToken ct)
    {
        var data = await query
            .Where(t => t.Sla != null && (t.Sla.FirstResponseDueAtUtc != null || t.Sla.ResolutionDueAtUtc != null))
            .GroupBy(t => t.SupportTeam != null ? t.SupportTeam.Name : "Unrouted")
            .Select(g => new
            {
                Team = g.Key,
                Total = g.Count(),
                Breached = g.Count(t => t.Sla!.FirstResponseBreached || t.Sla.ResolutionBreached),
            })
            .ToListAsync(ct);
        var rows = data
            .Select(x => (IReadOnlyList<object?>)[x.Team, x.Total, x.Breached, x.Total == 0 ? 100.0 : Math.Round(100.0 * (x.Total - x.Breached) / x.Total, 1)])
            .ToList();
        return new ReportResult("SLA Compliance", ["Team", "Tickets with SLA", "Breached", "Compliance %"], rows);
    }

    private async Task<ReportResult> TicketRowsAsync(string title, IQueryable<Domain.Entities.Ticket> query, CancellationToken ct)
    {
        var data = await query
            .OrderByDescending(t => t.CreatedAtUtc)
            .Take(MaxRows)
            .Select(t => new
            {
                t.TicketNumber,
                t.Subject,
                Status = t.Status,
                Priority = t.Priority,
                Team = t.SupportTeam != null ? t.SupportTeam.Name : null,
                Assignee = t.AssignedToUser != null ? t.AssignedToUser.DisplayName : null,
                t.RequesterEmail,
                t.CreatedAtUtc,
                t.ReopenCount,
            })
            .ToListAsync(ct);
        var rows = data
            .Select(t => (IReadOnlyList<object?>)
            [
                t.TicketNumber, t.Subject, t.Status.ToDisplayName(), t.Priority.ToDisplayName(),
                t.Team ?? "-", t.Assignee ?? "-", t.RequesterEmail,
                t.CreatedAtUtc.UtcDateTime.ToString("u", CultureInfo.InvariantCulture), t.ReopenCount,
            ])
            .ToList();
        return new ReportResult(title, ["Ticket", "Subject", "Status", "Priority", "Team", "Assignee", "Requester", "Created (UTC)", "Reopens"], rows);
    }

    /// <summary>RFC 4180 CSV export.</summary>
    public static byte[] ToCsv(ReportResult report)
    {
        var sb = new StringBuilder();
        AppendCsvRow(sb, report.Columns.Cast<object?>());
        foreach (var row in report.Rows)
        {
            AppendCsvRow(sb, row);
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static void AppendCsvRow(StringBuilder sb, IEnumerable<object?> values)
    {
        sb.AppendLine(string.Join(',', values.Select(v =>
        {
            var s = Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty;
            return s.Contains(',') || s.Contains('"') || s.Contains('\n')
                ? '"' + s.Replace("\"", "\"\"") + '"'
                : s;
        })));
    }
}
