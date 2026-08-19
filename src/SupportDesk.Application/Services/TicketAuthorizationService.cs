using Microsoft.EntityFrameworkCore;
using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Common;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Application.Services;

/// <summary>Server-side team-level authorization. Admins see everything; consultants
/// only tickets of teams they belong to (plus tickets assigned directly to them
/// and unassigned/unrouted tickets, so new mail is never invisible to everyone).</summary>
public class TicketAuthorizationService
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUser _currentUser;

    public TicketAuthorizationService(IApplicationDbContext db, ICurrentUser currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<Guid>> GetAccessibleTeamIdsAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is null)
        {
            return [];
        }

        return await _db.SupportTeamMembers.AsNoTracking()
            .Where(m => m.UserId == _currentUser.UserId)
            .Select(m => m.SupportTeamId)
            .ToListAsync(ct);
    }

    /// <summary>Applies team-level visibility to a ticket query.</summary>
    public async Task<IQueryable<Ticket>> ApplyVisibilityAsync(IQueryable<Ticket> query, CancellationToken ct)
    {
        if (_currentUser.IsAdmin)
        {
            return query;
        }

        var teamIds = await GetAccessibleTeamIdsAsync(ct);
        var userId = _currentUser.UserId;
        return query.Where(t =>
            t.SupportTeamId == null ||
            teamIds.Contains(t.SupportTeamId.Value) ||
            (userId != null && t.AssignedToUserId == userId));
    }

    public async Task EnsureCanAccessTicketAsync(Ticket ticket, CancellationToken ct)
    {
        if (_currentUser.IsAdmin)
        {
            return;
        }

        if (ticket.SupportTeamId is null || ticket.AssignedToUserId == _currentUser.UserId)
        {
            return;
        }

        var teamIds = await GetAccessibleTeamIdsAsync(ct);
        if (!teamIds.Contains(ticket.SupportTeamId.Value))
        {
            throw new ForbiddenException("You do not have access to this ticket's team.");
        }
    }
}
