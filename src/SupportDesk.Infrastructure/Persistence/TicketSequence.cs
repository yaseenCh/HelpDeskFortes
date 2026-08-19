namespace SupportDesk.Infrastructure.Persistence;

/// <summary>Per-year ticket number counter. Incremented atomically with
/// INSERT .. ON CONFLICT DO UPDATE .. RETURNING, so concurrent ticket creation
/// can never produce duplicate numbers.</summary>
public class TicketSequence
{
    public int Year { get; set; }
    public long LastValue { get; set; }
}
