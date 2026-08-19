namespace SupportDesk.Application.Abstractions;

/// <summary>Ambient identity of the caller. In the web app this is backed by the
/// authenticated principal; in the worker it is the system identity.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid? UserId { get; }
    string? Email { get; }
    string DisplayName { get; }
    bool IsAdmin { get; }

    /// <summary>Stable string used in audit columns ("system" for background processing).</summary>
    string AuditName { get; }
}

/// <summary>Identity used by background processing.</summary>
public sealed class SystemUser : ICurrentUser
{
    public bool IsAuthenticated => true;
    public Guid? UserId => null;
    public string? Email => null;
    public string DisplayName => "System";
    public bool IsAdmin => true;
    public string AuditName => "system";
}
