using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Services;

/// <summary>Single authority for allowed ticket status transitions.</summary>
public static class TicketStateMachine
{
    private static readonly IReadOnlyDictionary<TicketStatus, TicketStatus[]> Allowed =
        new Dictionary<TicketStatus, TicketStatus[]>
        {
            [TicketStatus.New] = [TicketStatus.Open],
            [TicketStatus.Open] = [TicketStatus.PendingCustomer, TicketStatus.PendingInternal, TicketStatus.Resolved],
            [TicketStatus.PendingCustomer] = [TicketStatus.Open, TicketStatus.Resolved],
            [TicketStatus.PendingInternal] = [TicketStatus.Open, TicketStatus.Resolved],
            [TicketStatus.Resolved] = [TicketStatus.Open, TicketStatus.Closed],
            [TicketStatus.Closed] = [TicketStatus.Open],
        };

    /// <param name="allowReopenClosed">Whether Closed → Open is currently allowed by configuration.</param>
    public static bool CanTransition(TicketStatus from, TicketStatus to, bool allowReopenClosed = true)
    {
        if (from == to)
        {
            return false;
        }

        if (from == TicketStatus.Closed && to == TicketStatus.Open && !allowReopenClosed)
        {
            return false;
        }

        return Allowed.TryGetValue(from, out var targets) && targets.Contains(to);
    }

    /// <summary>Validates a transition and throws <see cref="InvalidStatusTransitionException"/> when not allowed.</summary>
    public static void EnsureTransition(TicketStatus from, TicketStatus to, bool allowReopenClosed = true)
    {
        if (!CanTransition(from, to, allowReopenClosed))
        {
            throw new InvalidStatusTransitionException(from.ToDisplayName(), to.ToDisplayName());
        }
    }

    public static IReadOnlyList<TicketStatus> AllowedTargets(TicketStatus from, bool allowReopenClosed = true)
        => Allowed.TryGetValue(from, out var targets)
            ? targets.Where(t => CanTransition(from, t, allowReopenClosed)).ToArray()
            : Array.Empty<TicketStatus>();
}

public static class TicketEnumExtensions
{
    public static string ToDisplayName(this TicketStatus status) => status switch
    {
        TicketStatus.New => "New",
        TicketStatus.Open => "Open",
        TicketStatus.PendingCustomer => "Pending Customer",
        TicketStatus.PendingInternal => "Pending Internal",
        TicketStatus.Resolved => "Resolved",
        TicketStatus.Closed => "Closed",
        _ => status.ToString(),
    };

    public static string ToDisplayName(this TicketPriority priority) => priority switch
    {
        TicketPriority.Low => "Low",
        TicketPriority.Normal => "Normal",
        TicketPriority.High => "High",
        TicketPriority.Critical => "Critical",
        _ => priority.ToString(),
    };
}
