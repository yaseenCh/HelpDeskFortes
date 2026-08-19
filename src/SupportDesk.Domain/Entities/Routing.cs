using SupportDesk.Domain.Common;

namespace SupportDesk.Domain.Entities;

/// <summary>Database-configurable routing rule. Rules are evaluated in ascending
/// <see cref="Priority"/> order; the first rule whose conditions all match wins.</summary>
public class RoutingRule : AuditableEntity, ISoftDeletable
{
    public required string RuleName { get; set; }
    public int Priority { get; set; }
    public bool Enabled { get; set; } = true;

    public Guid DestinationTeamId { get; set; }
    public SupportTeam? DestinationTeam { get; set; }

    /// <summary>Optional default priority applied when this rule matches.</summary>
    public TicketPriority? SetPriority { get; set; }

    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }

    public ICollection<RoutingRuleCondition> Conditions { get; set; } = new List<RoutingRuleCondition>();
}

public class RoutingRuleCondition : Entity
{
    public Guid RoutingRuleId { get; set; }
    public RoutingRule? RoutingRule { get; set; }

    public RoutingSourceField SourceField { get; set; }
    public RoutingOperator Operator { get; set; }

    /// <summary>Comparison value. For ContainsAny this is a list separated by ';' or newlines.</summary>
    public required string Value { get; set; }
}
