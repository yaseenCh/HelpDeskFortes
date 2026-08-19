using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Entities;

/// <summary>Internal user of the SupportDesk application (consultant or admin).
/// External requesters are NOT users; they are tracked per ticket as participants.</summary>
public class User : AuditableEntity, ISoftDeletable
{
    /// <summary>Entra ID object id (oid claim). Null for development-only accounts.</summary>
    public string? ExternalObjectId { get; set; }

    public required string Email { get; set; }
    public required string DisplayName { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>PBKDF2 hash for local (email + password) login. Null when the user
    /// signs in exclusively through Entra ID / development login.</summary>
    public string? PasswordHash { get; set; }

    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }

    public ICollection<UserRole> Roles { get; set; } = new List<UserRole>();
    public ICollection<SupportTeamMember> TeamMemberships { get; set; } = new List<SupportTeamMember>();
}

public class Role : Entity
{
    public const string Admin = "Admin";
    public const string Consultant = "Consultant";

    public required string Name { get; set; }
    public string? Description { get; set; }
}

public class UserRole
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
}
