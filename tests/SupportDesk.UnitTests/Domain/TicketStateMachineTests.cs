using SupportDesk.Domain;
using SupportDesk.Domain.Common;
using SupportDesk.Domain.Services;
using Xunit;

namespace SupportDesk.UnitTests.Domain;

public class TicketStateMachineTests
{
    [Theory]
    [InlineData(TicketStatus.New, TicketStatus.Open)]
    [InlineData(TicketStatus.Open, TicketStatus.PendingCustomer)]
    [InlineData(TicketStatus.Open, TicketStatus.PendingInternal)]
    [InlineData(TicketStatus.Open, TicketStatus.Resolved)]
    [InlineData(TicketStatus.PendingCustomer, TicketStatus.Open)]
    [InlineData(TicketStatus.PendingCustomer, TicketStatus.Resolved)]
    [InlineData(TicketStatus.PendingInternal, TicketStatus.Open)]
    [InlineData(TicketStatus.PendingInternal, TicketStatus.Resolved)]
    [InlineData(TicketStatus.Resolved, TicketStatus.Open)]
    [InlineData(TicketStatus.Resolved, TicketStatus.Closed)]
    public void Allows_valid_transitions(TicketStatus from, TicketStatus to)
        => Assert.True(TicketStateMachine.CanTransition(from, to));

    [Theory]
    [InlineData(TicketStatus.New, TicketStatus.Resolved)]
    [InlineData(TicketStatus.New, TicketStatus.Closed)]
    [InlineData(TicketStatus.New, TicketStatus.PendingCustomer)]
    [InlineData(TicketStatus.Open, TicketStatus.Closed)]
    [InlineData(TicketStatus.Open, TicketStatus.New)]
    [InlineData(TicketStatus.PendingCustomer, TicketStatus.PendingInternal)]
    [InlineData(TicketStatus.PendingCustomer, TicketStatus.Closed)]
    [InlineData(TicketStatus.PendingInternal, TicketStatus.Closed)]
    [InlineData(TicketStatus.Resolved, TicketStatus.PendingCustomer)]
    [InlineData(TicketStatus.Closed, TicketStatus.Resolved)]
    [InlineData(TicketStatus.Closed, TicketStatus.Closed)]
    public void Rejects_invalid_transitions(TicketStatus from, TicketStatus to)
        => Assert.False(TicketStateMachine.CanTransition(from, to));

    [Fact]
    public void Closed_to_open_depends_on_configuration()
    {
        Assert.True(TicketStateMachine.CanTransition(TicketStatus.Closed, TicketStatus.Open, allowReopenClosed: true));
        Assert.False(TicketStateMachine.CanTransition(TicketStatus.Closed, TicketStatus.Open, allowReopenClosed: false));
    }

    [Fact]
    public void Same_status_is_not_a_transition()
        => Assert.False(TicketStateMachine.CanTransition(TicketStatus.Open, TicketStatus.Open));

    [Fact]
    public void EnsureTransition_throws_for_invalid()
        => Assert.Throws<InvalidStatusTransitionException>(
            () => TicketStateMachine.EnsureTransition(TicketStatus.New, TicketStatus.Closed));

    [Fact]
    public void AllowedTargets_respects_configuration()
    {
        Assert.Contains(TicketStatus.Open, TicketStateMachine.AllowedTargets(TicketStatus.Closed, allowReopenClosed: true));
        Assert.Empty(TicketStateMachine.AllowedTargets(TicketStatus.Closed, allowReopenClosed: false));
    }

    [Fact]
    public void Display_names_have_spaces()
    {
        Assert.Equal("Pending Customer", TicketStatus.PendingCustomer.ToDisplayName());
        Assert.Equal("Pending Internal", TicketStatus.PendingInternal.ToDisplayName());
    }
}
