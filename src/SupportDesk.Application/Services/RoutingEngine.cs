using Microsoft.EntityFrameworkCore;
using SupportDesk.Application.Abstractions;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;

namespace SupportDesk.Application.Services;

/// <summary>Pure evaluation of routing rule conditions (unit-testable without a database).</summary>
public static class RoutingRuleEvaluator
{
    public static bool Matches(RoutingRule rule, EmailClassificationInput input)
        => rule.Enabled && rule.Conditions.Count > 0 && rule.Conditions.All(c => MatchesCondition(c, input));

    public static bool MatchesCondition(RoutingRuleCondition condition, EmailClassificationInput input)
    {
        var source = condition.SourceField switch
        {
            RoutingSourceField.Sender => input.SenderEmail,
            RoutingSourceField.SenderDomain => input.SenderEmail.Split('@').LastOrDefault() ?? string.Empty,
            RoutingSourceField.Recipient => input.RecipientEmail ?? string.Empty,
            RoutingSourceField.Subject => input.Subject ?? string.Empty,
            RoutingSourceField.Body => input.Body ?? string.Empty,
            RoutingSourceField.SubjectOrBody => (input.Subject ?? string.Empty) + "\n" + (input.Body ?? string.Empty),
            _ => string.Empty,
        };

        return Apply(condition.Operator, source, condition.Value);
    }

    private static bool Apply(RoutingOperator op, string source, string value)
    {
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        return op switch
        {
            RoutingOperator.Equals => string.Equals(source.Trim(), value.Trim(), cmp),
            RoutingOperator.Contains => source.Contains(value.Trim(), cmp),
            RoutingOperator.ContainsAny => SplitList(value).Any(v => source.Contains(v, cmp)),
            RoutingOperator.StartsWith => source.Trim().StartsWith(value.Trim(), cmp),
            RoutingOperator.EndsWith => source.Trim().EndsWith(value.Trim(), cmp),
            _ => false,
        };
    }

    private static IEnumerable<string> SplitList(string value)
        => value.Split([';', '\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>MVP classification: first matching database routing rule wins
/// (ordered by rule priority). Replaceable later by an AI classifier via
/// <see cref="ITicketClassificationService"/>.</summary>
public class RuleBasedTicketClassificationService : ITicketClassificationService
{
    private readonly IApplicationDbContext _db;

    public RuleBasedTicketClassificationService(IApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<ClassificationResult> ClassifyAsync(EmailClassificationInput input, CancellationToken ct)
    {
        var rules = await _db.RoutingRules.AsNoTracking()
            .Include(r => r.Conditions)
            .Where(r => r.Enabled && !r.IsDeleted)
            .OrderBy(r => r.Priority).ThenBy(r => r.CreatedAtUtc)
            .ToListAsync(ct);

        foreach (var rule in rules)
        {
            if (RoutingRuleEvaluator.Matches(rule, input))
            {
                return new ClassificationResult(rule.DestinationTeamId, rule.SetPriority, rule.RuleName);
            }
        }

        return new ClassificationResult(null, null, null);
    }
}
