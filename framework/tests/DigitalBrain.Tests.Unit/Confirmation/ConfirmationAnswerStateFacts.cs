using DigitalBrain.Confirmation;
using static DigitalBrain.Tests.Unit.Confirmation.ConfirmationStateFacts;

namespace DigitalBrain.Tests.Unit.Confirmation;

public sealed class ConfirmationAnswerStateFacts
{
    [Fact]
    public void AnswerResolvesPendingConfirmation()
    {
        var state = Moved(new ConfirmationState().Request(Plan("cf-ans"), Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;

        var approver = ConfirmationPrincipal.Person("user-1");
        var transition = Moved(state.Answer("cf-ans", approve: true, Answerer.Person("user-1"), T1));
        Assert.NotNull(transition.Next.Known("cf-ans"));
        Assert.Equal(ConfirmationOutcome.Approved, transition.Next.Known("cf-ans")!.Outcome);
        Assert.Empty(Pending(transition.Next));

        var resolved = Assert.IsType<ConfirmationResolved>(Assert.Single(transition.Signals));
        Assert.Equal((ConfirmationOutcome.Approved, approver), (resolved.Outcome, resolved.Approver));
    }

    [Fact]
    public void AnswerRejectsSelfApprovalByApp()
    {
        var state = Moved(new ConfirmationState().Request(Plan("cf-self"), Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;

        var transition = Moved(state.Answer("cf-self", approve: true, Answerer.From(Requester), T1));
        var known = transition.Next.Known("cf-self");
        Assert.NotNull(known);
        Assert.Equal((ConfirmationOutcome.Denied, ConfirmationDenyReason.SelfApproval), (known.Outcome, known.Reason));
    }

    [Fact]
    public void WithdrawCancelsPendingConfirmation()
    {
        var state = Moved(new ConfirmationState().Request(Plan("cf-with"), Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;

        var transition = Moved(state.Withdraw("cf-with", T1));
        Assert.Equal((ConfirmationOutcome.Denied, ConfirmationDenyReason.PlanInvalid), (transition.Next.Known("cf-with")?.Outcome, transition.Next.Known("cf-with")?.Reason));
        Assert.Empty(Pending(transition.Next));
    }

    [Fact]
    public void ExpireExpiresTimedOutConfirmations()
    {
        var state = Moved(new ConfirmationState().Request(Plan("cf-exp", expiry: TimeSpan.FromMinutes(1)), Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;

        var transition = Moved(state.Expire("cf-exp", T0.AddMinutes(2)));
        Assert.Equal((ConfirmationOutcome.Expired, ConfirmationDenyReason.Expired), (transition.Next.Known("cf-exp")?.Outcome, transition.Next.Known("cf-exp")?.Reason));
        Assert.Empty(Pending(transition.Next));
    }

    [Fact]
    public void BoundNeverEvictsPersonAnsweredEntriesWithUnaskedEntries()
    {
        var state = new ConfirmationState();
        var approver = ConfirmationPrincipal.Person("alice");

        for (var i = 0; i < 5; i++)
        {
            var p = Plan($"answered-{i}") with { RequiresPerson = true };
            state = Moved(state.Request(p, Requester, "flow", ConfirmationPolicy.Always, T0)).Next;
            state = Moved(state.Answer($"answered-{i}", approve: true, Answerer.From(approver, direct: true), T1)).Next;
        }

        for (var i = 0; i < 60; i++)
        {
            state = Moved(state.Request(Plan($"unasked-{i}", destructive: false), Requester, "app", ConfirmationPolicy.DestructiveOnly, T1)).Next;
        }

        Assert.Equal(ConfirmationState.MaxEntries, state.Entries.Length);
        for (var i = 0; i < 5; i++)
        {
            var known = state.Known($"answered-{i}");
            Assert.NotNull(known);
            Assert.False(known.Skipped);
            Assert.Equal(ConfirmationOutcome.Approved, known.Outcome);
        }
    }

    [Fact]
    public void AnswerWhenRequiresPersonAndNotPersonIsRefusedWithoutPoisoningPendingPlan()
    {
        var state = Moved(new ConfirmationState().Request(Plan("cf-human-only") with { RequiresPerson = true }, Requester, "flow-1", ConfirmationPolicy.Always, T0)).Next;
        var agentApprover = Answerer.Agent("agent-1");
        var relayedPerson = Answerer.RelayedPerson("alice");

        Assert.IsType<ConfirmationRefusals.PersonOnly>(state.Answer("cf-human-only", approve: true, agentApprover, T1).Value);
        Assert.IsType<ConfirmationRefusals.PersonOnly>(state.Answer("cf-human-only", approve: false, agentApprover, T1).Value);
        Assert.IsType<ConfirmationRefusals.PersonOnly>(state.Answer("cf-human-only", approve: true, relayedPerson, T1).Value);

        Assert.Single(Pending(state));
        Assert.Null(state.Known("cf-human-only"));
    }

    [Fact]
    public void AnswerWhenNotPersonDeniesRecordsSelfApprovalNotByPerson()
    {
        var state = Moved(new ConfirmationState().Request(Plan("cf-nonperson-deny") with { RequiresPerson = false }, Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;

        var transition = Moved(state.Answer("cf-nonperson-deny", approve: false, Answerer.Agent("agent-1"), T1));
        var known = transition.Next.Known("cf-nonperson-deny");
        Assert.NotNull(known);
        Assert.Equal((ConfirmationOutcome.Denied, ConfirmationDenyReason.SelfApproval), (known.Outcome, known.Reason));
    }

    [Fact]
    public void AnswererOfRejectsForeignBrainAndDerivesDirectPersonAuthority()
    {
        var brain = new BrainId("b1");
        var other = new BrainId("b2");
        var alice = new DigitalBrain.Access.Actor.Person("alice", "acc-1");
        var neuron = new NeuronId(brain, "flow.x", "run-1");

        Assert.Throws<UnauthorizedAccessException>(() => Answerer.Of(new DigitalBrain.Access.Caller(alice, other), brain));
        Assert.True(Answerer.Of(new DigitalBrain.Access.Caller(alice, brain), brain).IsPerson);
        Assert.False(Answerer.Of(new DigitalBrain.Access.Caller(alice, brain, via: neuron), brain).IsPerson);
        Assert.False(Answerer.Of(new DigitalBrain.Access.Caller(alice, brain, conversation: "conv-1"), brain).IsPerson);
        Assert.False(Answerer.Of(new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Agent(alice), brain), brain).IsPerson);
        Assert.Throws<UnauthorizedAccessException>(() => Answerer.Of(null, brain));
    }
}
