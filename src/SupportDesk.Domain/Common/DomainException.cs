namespace SupportDesk.Domain.Common;

/// <summary>Business rule violation. Maps to HTTP 422 at the API boundary.</summary>
public class DomainException : Exception
{
    public DomainException(string message) : base(message)
    {
    }
}

/// <summary>Raised when a ticket status transition is not allowed by the state machine.</summary>
public sealed class InvalidStatusTransitionException : DomainException
{
    public InvalidStatusTransitionException(string from, string to)
        : base($"Status transition from '{from}' to '{to}' is not allowed.")
    {
    }
}
