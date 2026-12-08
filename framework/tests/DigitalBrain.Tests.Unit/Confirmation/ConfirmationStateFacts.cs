using DigitalBrain.Confirmation;
using DigitalBrain.Rules;
using Xunit;

namespace DigitalBrain.Tests.Unit.Confirmation;

public sealed class ConfirmationStateFacts
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T1 = T0.AddMinutes(1);
    private static readonly ConfirmationPrincipal Requester = ConfirmationPrincipal.App("app-1");

    private static ConfirmationPlan Plan(string id = "plan-1", bool destructive = true, TimeSpan? expiry = null) =>
        new(id, ConfirmationAction.Delete, destructive, "Title", "Body", "Yes", "No", "Target")
        {
            Expiry = expiry ?? TimeSpan.FromMinutes(2),
        };

    private static ConfirmationRequested[] Pending(ConfirmationState s) =>
        s.Entries.Where(e => e.Result is null).Select(e => e.Request).ToArray();

    private static Transition<ConfirmationState> Moved(Outcome<ConfirmationState> outcome) =>
        Assert.IsType<Transition<ConfirmationState>>(outcome.Value);

    [Fact]
    public void Request_EnforcesPoliciesPendingLimitsExpiryCapsIdempotencyAndAntiSquatting()
    {
        var state = new ConfirmationState();
        var t1 = Moved(state.Request(Plan("cf-1"), Requester, "caller-1", ConfirmationPolicy.DestructiveOnly, T0));
        Assert.Null(t1.Next.Known("cf-1"));
        Assert.Equal("cf-1", Assert.IsType<ConfirmationRequested>(Assert.Single(t1.Signals)).PlanId);
        Assert.Equal("cf-1", Assert.Single(Pending(t1.Next)).Plan.Id);

        var auto = Moved(new ConfirmationState().Request(Plan("cf-auto"), Requester, "caller-1", ConfirmationPolicy.Never, T0));
        Assert.Equal((ConfirmationOutcome.Approved, true), (auto.Next.Known("cf-auto")!.Outcome, auto.Next.Known("cf-auto")!.Skipped));
        Assert.Empty(Pending(auto.Next));

        // 20 pending limit per raiser, distinct raisers allowed
        var capped = new ConfirmationState();
        var r1 = ConfirmationPrincipal.App("app-1");
        var r2 = ConfirmationPrincipal.App("app-2");
        for (var i = 0; i < ConfirmationState.PendingLimit; i++)
        {
            capped = Moved(capped.Request(Plan($"r1-{i}"), r1, "raiser-1", ConfirmationPolicy.Always, T0)).Next;
        }
        Assert.IsType<ConfirmationRefusals.TooManyWaiting>(capped.Request(Plan("r1-over"), r1, "raiser-1", ConfirmationPolicy.Always, T0).Value);
        var withR2 = Moved(capped.Request(Plan("r2-0"), r2, "raiser-2", ConfirmationPolicy.Always, T0)).Next;
        Assert.Equal(ConfirmationState.PendingLimit + 1, Pending(withR2).Length);

        // Max ID length + expiry caps
        Assert.Throws<ArgumentException>(() => new ConfirmationState().Request(Plan(new string('x', 129)), Requester, "caller-1", ConfirmationPolicy.Always, T0));
        var capped5m = Moved(new ConfirmationState().Request(Plan("cf-long", expiry: TimeSpan.FromHours(1)), Requester, "caller-1", ConfirmationPolicy.Always, T0));
        Assert.Equal(T0.AddMinutes(5), Pending(capped5m.Next)[0].ExpiresAt);

        var t48 = Moved(new ConfirmationState().Request(Plan("cf-48h", expiry: TimeSpan.FromHours(48)) with { RequiresPerson = true }, Requester, "flow-1", ConfirmationPolicy.Always, T0));
        Assert.Equal(T0.AddHours(48), Pending(t48.Next)[0].ExpiresAt);
        var t14 = Moved(t48.Next.Request(Plan("cf-14d", expiry: TimeSpan.FromDays(14)) with { RequiresPerson = true }, Requester, "flow-1", ConfirmationPolicy.Always, T0));
        Assert.Equal(T0.AddDays(7), Pending(t14.Next).Single(e => e.PlanId == "cf-14d").ExpiresAt);

        // Idempotency & anti-squatting
        var original = Plan("cf-squat") with { RequiresPerson = false, Kind = "benign", Subject = "item-1" };
        var sq = Moved(new ConfirmationState().Request(original, Requester, "caller-same", ConfirmationPolicy.Always, T0)).Next;
        Assert.IsType<ConfirmationRefusals.AlreadyAsked>(sq.Request(original, Requester, "caller-same", ConfirmationPolicy.Always, T0).Value);
        Assert.IsType<ConfirmationRefusals.AlreadyRequested>(sq.Request(original, Requester, "caller-2", ConfirmationPolicy.Always, T0).Value);
        Assert.IsType<ConfirmationRefusals.AlreadyRequested>(sq.Request(original with { RequiresPerson = true }, Requester, "caller-same", ConfirmationPolicy.Always, T0).Value);
        Assert.IsType<ConfirmationRefusals.AlreadyRequested>(sq.Request(original with { Kind = "pr-merge" }, Requester, "caller-same", ConfirmationPolicy.Always, T0).Value);
        Assert.IsType<ConfirmationRefusals.AlreadyRequested>(sq.Request(original with { Subject = "item-2" }, Requester, "caller-same", ConfirmationPolicy.Always, T0).Value);
    }

    [Fact]
    public void AnswerWithdrawExpireBoundAndAnswererOf_EnforcePersonAuthorityAndRetentionInvariants()
    {
        var s1 = Moved(new ConfirmationState().Request(Plan("cf-ans"), Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;
        var resolved = Moved(s1.Answer("cf-ans", approve: true, Answerer.Person("user-1"), T1));
        Assert.Equal(ConfirmationOutcome.Approved, resolved.Next.Known("cf-ans")!.Outcome);
        Assert.Equal(ConfirmationPrincipal.Person("user-1"), Assert.IsType<ConfirmationResolved>(Assert.Single(resolved.Signals)).Approver);

        var selfApp = Moved(new ConfirmationState().Request(Plan("cf-self"), Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;
        var deniedSelf = Moved(selfApp.Answer("cf-self", approve: true, Answerer.From(Requester), T1));
        Assert.Equal((ConfirmationOutcome.Denied, ConfirmationDenyReason.SelfApproval), (deniedSelf.Next.Known("cf-self")!.Outcome, deniedSelf.Next.Known("cf-self")!.Reason));

        var nonPerson = Moved(new ConfirmationState().Request(Plan("cf-nonperson") with { RequiresPerson = false }, Requester, "caller-1", ConfirmationPolicy.Always, T0)).Next;
        var nonPersonDenied = Moved(nonPerson.Answer("cf-nonperson", approve: false, Answerer.Agent("agent-1"), T1));
        Assert.Equal((ConfirmationOutcome.Denied, ConfirmationDenyReason.SelfApproval), (nonPersonDenied.Next.Known("cf-nonperson")!.Outcome, nonPersonDenied.Next.Known("cf-nonperson")!.Reason));

        var humanOnly = Moved(new ConfirmationState().Request(Plan("cf-human") with { RequiresPerson = true }, Requester, "flow-1", ConfirmationPolicy.Always, T0)).Next;
        Assert.IsType<ConfirmationRefusals.PersonOnly>(humanOnly.Answer("cf-human", approve: true, Answerer.Agent("agent-1"), T1).Value);
        Assert.IsType<ConfirmationRefusals.PersonOnly>(humanOnly.Answer("cf-human", approve: false, Answerer.Agent("agent-1"), T1).Value);
        Assert.IsType<ConfirmationRefusals.PersonOnly>(humanOnly.Answer("cf-human", approve: true, Answerer.RelayedPerson("alice"), T1).Value);
        Assert.Single(Pending(humanOnly));

        var withdrawn = Moved(Moved(new ConfirmationState().Request(Plan("cf-with"), Requester, "c1", ConfirmationPolicy.Always, T0)).Next.Withdraw("cf-with", T1));
        Assert.Equal((ConfirmationOutcome.Denied, ConfirmationDenyReason.PlanInvalid), (withdrawn.Next.Known("cf-with")!.Outcome, withdrawn.Next.Known("cf-with")!.Reason));

        var expired = Moved(Moved(new ConfirmationState().Request(Plan("cf-exp", expiry: TimeSpan.FromMinutes(1)), Requester, "c1", ConfirmationPolicy.Always, T0)).Next.Expire("cf-exp", T0.AddMinutes(2)));
        Assert.Equal((ConfirmationOutcome.Expired, ConfirmationDenyReason.Expired), (expired.Next.Known("cf-exp")!.Outcome, expired.Next.Known("cf-exp")!.Reason));

        // Bound retention never evicts person-answered entries when flooded with skipped entries
        var bounded = new ConfirmationState();
        var alicePrincipal = ConfirmationPrincipal.Person("alice");
        for (var i = 0; i < 5; i++)
        {
            bounded = Moved(bounded.Request(Plan($"answered-{i}") with { RequiresPerson = true }, Requester, "flow", ConfirmationPolicy.Always, T0)).Next;
            bounded = Moved(bounded.Answer($"answered-{i}", approve: true, Answerer.From(alicePrincipal, direct: true), T1)).Next;
        }
        for (var i = 0; i < 60; i++)
        {
            bounded = Moved(bounded.Request(Plan($"unasked-{i}", destructive: false), Requester, "app", ConfirmationPolicy.DestructiveOnly, T1)).Next;
        }
        Assert.Equal(ConfirmationState.MaxEntries, bounded.Entries.Length);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal((ConfirmationOutcome.Approved, false), (bounded.Known($"answered-{i}")!.Outcome, bounded.Known($"answered-{i}")!.Skipped));
        }

        // Answerer.Of authority derivation
        var brain = new BrainId("b1");
        var other = new BrainId("b2");
        var alice = new DigitalBrain.Access.Actor.Person("alice", "acc-1");
        var neuron = new NeuronId(brain, "flow.x", "run-1");
        Assert.Throws<UnauthorizedAccessException>(() => Answerer.Of(new DigitalBrain.Access.Caller(alice, other), brain));
        Assert.Throws<UnauthorizedAccessException>(() => Answerer.Of(null, brain));
        Assert.True(Answerer.Of(new DigitalBrain.Access.Caller(alice, brain), brain).IsPerson);
        Assert.False(Answerer.Of(new DigitalBrain.Access.Caller(alice, brain, via: neuron), brain).IsPerson);
        Assert.False(Answerer.Of(new DigitalBrain.Access.Caller(alice, brain, conversation: "conv-1"), brain).IsPerson);
        Assert.False(Answerer.Of(new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Agent(alice), brain), brain).IsPerson);
    }
}
