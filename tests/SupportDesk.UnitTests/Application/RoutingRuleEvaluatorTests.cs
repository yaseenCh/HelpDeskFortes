using SupportDesk.Application.Abstractions;
using SupportDesk.Application.Services;
using SupportDesk.Domain;
using SupportDesk.Domain.Entities;
using Xunit;

namespace SupportDesk.UnitTests.Application;

public class RoutingRuleEvaluatorTests
{
    private static RoutingRule Rule(params RoutingRuleCondition[] conditions) => new()
    {
        RuleName = "test",
        Enabled = true,
        DestinationTeamId = Guid.NewGuid(),
        Conditions = conditions.ToList(),
    };

    private static EmailClassificationInput Input(
        string sender = "john@company.com",
        string? subject = null,
        string? body = null,
        string? recipient = "support@company.com")
        => new(sender, recipient, subject, body);

    [Fact]
    public void ContainsAny_matches_keyword_list()
    {
        var rule = Rule(new RoutingRuleCondition
        {
            SourceField = RoutingSourceField.SubjectOrBody,
            Operator = RoutingOperator.ContainsAny,
            Value = "invoice;finance;payment;GL;posting",
        });

        Assert.True(RoutingRuleEvaluator.Matches(rule, Input(subject: "Unable to post SAP invoice")));
        Assert.True(RoutingRuleEvaluator.Matches(rule, Input(body: "the GL account is wrong")));
        Assert.False(RoutingRuleEvaluator.Matches(rule, Input(subject: "sales order stuck")));
    }

    [Fact]
    public void Equals_is_case_insensitive_and_trims()
    {
        var rule = Rule(new RoutingRuleCondition
        {
            SourceField = RoutingSourceField.Sender,
            Operator = RoutingOperator.Equals,
            Value = " John@Company.com ",
        });
        Assert.True(RoutingRuleEvaluator.Matches(rule, Input(sender: "john@company.com")));
    }

    [Fact]
    public void SenderDomain_extracts_domain()
    {
        var rule = Rule(new RoutingRuleCondition
        {
            SourceField = RoutingSourceField.SenderDomain,
            Operator = RoutingOperator.Equals,
            Value = "company.com",
        });
        Assert.True(RoutingRuleEvaluator.Matches(rule, Input(sender: "a@company.com")));
        Assert.False(RoutingRuleEvaluator.Matches(rule, Input(sender: "a@other.com")));
    }

    [Fact]
    public void StartsWith_and_EndsWith()
    {
        var starts = Rule(new RoutingRuleCondition { SourceField = RoutingSourceField.Subject, Operator = RoutingOperator.StartsWith, Value = "URGENT" });
        var ends = Rule(new RoutingRuleCondition { SourceField = RoutingSourceField.Subject, Operator = RoutingOperator.EndsWith, Value = "failed" });
        Assert.True(RoutingRuleEvaluator.Matches(starts, Input(subject: "URGENT: prod down")));
        Assert.True(RoutingRuleEvaluator.Matches(ends, Input(subject: "delivery failed")));
        Assert.False(RoutingRuleEvaluator.Matches(starts, Input(subject: "not urgent")));
    }

    [Fact]
    public void All_conditions_must_match()
    {
        var rule = Rule(
            new RoutingRuleCondition { SourceField = RoutingSourceField.Subject, Operator = RoutingOperator.Contains, Value = "invoice" },
            new RoutingRuleCondition { SourceField = RoutingSourceField.SenderDomain, Operator = RoutingOperator.Equals, Value = "company.com" });
        Assert.True(RoutingRuleEvaluator.Matches(rule, Input(sender: "x@company.com", subject: "invoice error")));
        Assert.False(RoutingRuleEvaluator.Matches(rule, Input(sender: "x@other.com", subject: "invoice error")));
    }

    [Fact]
    public void Disabled_or_empty_rules_never_match()
    {
        var disabled = Rule(new RoutingRuleCondition { SourceField = RoutingSourceField.Subject, Operator = RoutingOperator.Contains, Value = "x" });
        disabled.Enabled = false;
        Assert.False(RoutingRuleEvaluator.Matches(disabled, Input(subject: "x")));
        Assert.False(RoutingRuleEvaluator.Matches(Rule(), Input(subject: "x")));
    }
}
