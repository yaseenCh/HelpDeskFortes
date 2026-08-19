using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SupportDesk.Application.Abstractions;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Application.Services;

/// <summary>Periodic housekeeping: auto-closing inactive resolved tickets and
/// removing expired secure tokens. Invoked by the worker.</summary>
public class MaintenanceService
{
    private readonly IApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly SettingsService _settings;
    private readonly TicketService _tickets;
    private readonly SecureTokenService _tokens;
    private readonly AuditService _audit;
    private readonly ILogger<MaintenanceService> _logger;

    public MaintenanceService(
        IApplicationDbContext db,
        IClock clock,
        SettingsService settings,
        TicketService tickets,
        SecureTokenService tokens,
        AuditService audit,
        ILogger<MaintenanceService> logger)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
        _tickets = tickets;
        _tokens = tokens;
        _audit = audit;
        _logger = logger;
    }

    /// <summary>Resolved tickets without customer activity for the configured number of days
    /// transition to Closed. Returns the number of closed tickets.</summary>
    public async Task<int> AutoCloseResolvedTicketsAsync(CancellationToken ct)
    {
        var days = await _settings.GetAutoCloseResolvedAfterDaysAsync(ct);
        if (days <= 0)
        {
            return 0;
        }

        var cutoff = _clock.UtcNow.AddDays(-days);
        var candidates = await _db.Tickets
            .Include(t => t.Sla)
            .Where(t => t.Status == TicketStatus.Resolved &&
                        t.ResolvedAtUtc != null && t.ResolvedAtUtc < cutoff &&
                        t.LastCustomerActivityAtUtc < cutoff)
            .OrderBy(t => t.ResolvedAtUtc)
            .Take(200)
            .ToListAsync(ct);

        foreach (var ticket in candidates)
        {
            await _tickets.TransitionAsync(ticket, TicketStatus.Closed, $"Auto-closed after {days} days of inactivity", ct);
            _audit.Log(AuditActions.TicketAutoClosed, nameof(Ticket), ticket.Id.ToString());
        }

        if (candidates.Count > 0)
        {
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("Auto-closed {Count} resolved tickets", candidates.Count);
        }

        return candidates.Count;
    }

    public async Task<int> CleanupExpiredTokensAsync(CancellationToken ct)
        => await _tokens.DeleteExpiredAsync(ct);
}
