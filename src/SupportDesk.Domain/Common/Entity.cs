namespace SupportDesk.Domain.Common;

/// <summary>Base type for all persisted entities. Uses GUID primary keys internally;
/// user-facing identifiers (e.g. ticket numbers) are separate.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.NewGuid();
}

/// <summary>Entity carrying creation/modification audit columns. All timestamps are UTC.</summary>
public abstract class AuditableEntity : Entity
{
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset? ModifiedAtUtc { get; set; }
    public string? ModifiedBy { get; set; }
}

/// <summary>Marker for entities that are soft-deleted rather than physically removed.</summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; set; }
    DateTimeOffset? DeletedAtUtc { get; set; }
    string? DeletedBy { get; set; }
}
