using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit.Confirmation;

public sealed class ConfirmationsNeuronFacts
{
    private static ConfirmationPlan Plan(string id = "cf-1") =>
        new(id, ConfirmationAction.Delete, true, "Title", "Body", "Yes", "No", "Target")
        {
            Expiry = TimeSpan.FromMinutes(2)
        };

    [Fact]
    public async Task RequestAndOutcomeWorkflow()
    {
        var context = new FakeNeuronContext(new NeuronId(new BrainId("b1"), "runtime.confirmations", "confirmations"));
        context.Caller = new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Person("alice", "acc-1"), new BrainId("b1"), standing: DigitalBrain.Access.Standing.Owner);
        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, context);

        var plan = Plan("cf-workflow");
        var result = await neuron.Request(plan);
        Assert.Null(result); // Pending human approval

        var inbox = await neuron.Read();
        Assert.Single(inbox.Pending);
        Assert.Equal("cf-workflow", inbox.Pending[0].Plan.Id);

        // Authoritative outcome check while pending returns null
        Assert.Null(await neuron.Outcome("cf-workflow"));

        // Resolve approve
        await neuron.Resolve("cf-workflow", approve: true);

        var outcome = await neuron.Outcome("cf-workflow");
        Assert.NotNull(outcome);
        Assert.Equal(ConfirmationOutcome.Approved, outcome.Outcome);
    }

    // Owner ruling (item 906): answering a question is the brain's owner's act, in person. A member the brain was shared with, a
    // delegated or remote person and another brain's person are refused outright and leave the question open; an agent acting for
    // the owner never approves it; the owner in person does.
    [Fact]
    public async Task OnlyTheOwnerInPersonAnswersAQuestion()
    {
        var brain = new BrainId("b1");
        var edge = DigitalBrain.Access.EdgeAuthority.CreateInternal();
        var context = new FakeNeuronContext(new NeuronId(brain, "runtime.confirmations", "confirmations"));
        var owner = TestCallers.Stand(edge.Person("alice", "acc-1", brain), DigitalBrain.Access.Standing.Owner);
        context.Caller = owner;
        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, context);
        Assert.Null(await neuron.Request(Plan("cf-owner")));

        DigitalBrain.Access.Caller[] refused =
        [
            TestCallers.Stand(edge.Person("bob", "acc-2", brain), DigitalBrain.Access.Standing.Member),
            TestCallers.With(edge.Person("alice", "acc-1", brain), DigitalBrain.Access.Standing.Owner, DigitalBrain.Access.Agency.Delegated.Undeclared("flow")),
            edge.VerifiedRemotePerson("alice", "acc-1", brain),
            edge.Person("alice", "acc-1", brain),
            TestCallers.Stand(edge.Person("alice", "acc-1", new BrainId("b2")), DigitalBrain.Access.Standing.Owner),
            // An owner-standing person inside a model conversation (an agent's turn; MCP stamps "mcp") would let an agent self-approve.
            TestCallers.Stand(edge.Person("alice", "acc-1", brain, "conv-1"), DigitalBrain.Access.Standing.Owner),
            TestCallers.Stand(edge.Person("alice", "acc-1", brain, "mcp"), DigitalBrain.Access.Standing.Owner),
            // An app principal stood as the owner is still an app.
            TestCallers.Stand(edge.Person(DigitalBrain.Capabilities.AppPrincipal.Id("b1/apps/notes"), "acc-1", brain), DigitalBrain.Access.Standing.Owner),
        ];
        foreach (var caller in refused)
        {
            context.Caller = caller;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-owner", approve: true));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.ResolveOption("cf-owner", 0));
        }
        context.Caller = owner;
        Assert.Null(await neuron.Outcome("cf-owner"));

        // An agent acting for the owner (as MCP stamps it, in its "mcp" conversation) may answer only to deny: it never approves.
        context.Caller = TestCallers.Stand(edge.Agent(new DigitalBrain.Access.Actor.Person("alice", "acc-1"), brain, "mcp"), DigitalBrain.Access.Standing.Owner);
        await neuron.Resolve("cf-owner", approve: true);
        context.Caller = owner;
        Assert.Equal(ConfirmationOutcome.Denied, (await neuron.Outcome("cf-owner"))!.Outcome);

        Assert.Null(await neuron.Request(Plan("cf-owner-2")));
        await neuron.Resolve("cf-owner-2", approve: true);
        Assert.Equal(ConfirmationOutcome.Approved, (await neuron.Outcome("cf-owner-2"))!.Outcome);

        // The owner pressing a button of a declared owner surface (Creator, Settings) of this brain is present too, and approves.
        Assert.Null(await neuron.Request(Plan("cf-owner-3")));
        context.Caller = TestCallers.Hop(owner, new NeuronId(brain, "app.surface", "default"), typeof(SurfaceScreen));
        Assert.IsType<DigitalBrain.Access.Agency.OwnerSurface>(context.Caller.Agency);
        await neuron.Resolve("cf-owner-3", approve: true);
        context.Caller = owner;
        Assert.Equal(ConfirmationOutcome.Approved, (await neuron.Outcome("cf-owner-3"))!.Outcome);
    }

    [DigitalBrain.Access.OwnerSurface] private sealed class SurfaceScreen;

    [Fact]
    public async Task AnsweringAQuestionThatIsNoLongerOpenSaysSo()
    {
        var context = new FakeNeuronContext(new NeuronId(new BrainId("b1"), "runtime.confirmations", "confirmations"));
        context.Caller = new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Person("alice", "acc-1"), new BrainId("b1"), standing: DigitalBrain.Access.Standing.Owner);
        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, context);
        await neuron.Request(Plan("cf-stale"));
        await neuron.Resolve("cf-stale", approve: true);

        await neuron.Resolve("cf-stale", approve: false);

        var rejected = Assert.Single(context.Published.OfType<DigitalBrain.Rules.Rejected>());
        Assert.Equal("confirmation.answer", rejected.Operation);
        Assert.Equal(["confirmation.not-open"], rejected.Rules);
        Assert.Equal(ConfirmationOutcome.Approved, (await neuron.Outcome("cf-stale"))!.Outcome);
    }

    [Fact]
    public async Task WithdrawCancelsPendingRequest()
    {
        var context = new FakeNeuronContext(new NeuronId(new BrainId("b1"), "runtime.confirmations", "confirmations"));
        context.Caller = new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Person("alice", "acc-1"), new BrainId("b1"), standing: DigitalBrain.Access.Standing.Owner);
        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, context);

        var plan = Plan("cf-withdraw");
        await neuron.Request(plan);

        await neuron.Withdraw("cf-withdraw");

        var outcome = await neuron.Outcome("cf-withdraw");
        Assert.NotNull(outcome);
        Assert.Equal(ConfirmationOutcome.Denied, outcome.Outcome);
        Assert.Equal(ConfirmationDenyReason.PlanInvalid, outcome.Reason);
    }

    [Fact]
    public async Task Resolve_RequiresPerson_RejectsNullAndAgentCallersWithoutPoisoningPendingPlan_ThenPersonSucceeds()
    {
        var brain = new BrainId("b1");
        var context = new FakeNeuronContext(new NeuronId(brain, "runtime.confirmations", "confirmations"));
        var raiserNeuron = new NeuronId(brain, "flow.feature-pr", "run-1");
        var alice = new DigitalBrain.Access.Actor.Person("alice", "acc-1");
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: raiserNeuron);

        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, context);

        var plan = Plan("cf-pr-human") with
        {
            RequiresPerson = true,
            Kind = "pr-approval",
            Subject = "repo#42",
            Expiry = TimeSpan.FromHours(48),
        };

        Assert.Null(await neuron.Request(plan));

        // 1. Unstamped / null caller MUST NOT count as a person and MUST NOT cancel/poison the pending plan
        context.Caller = null;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Read());
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: raiserNeuron);
        Assert.Null(await neuron.Outcome("cf-pr-human"));
        Assert.Single((await neuron.Read()).Pending);

        // 2. Agent caller MUST throw UnauthorizedAccessException and leave plan Pending
        context.Caller = new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Agent(alice), brain);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: false));
        Assert.Null(await neuron.Outcome("cf-pr-human"));
        Assert.Single((await neuron.Read()).Pending);

        // 3. Relayed person caller (via != null or conversation != null) MUST also throw and leave plan Pending
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: raiserNeuron);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: true));
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, conversation: "conv-1");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: true));
        Assert.Null(await neuron.Outcome("cf-pr-human"));

        // 4. Direct person caller without conversation succeeds and approves the preserved 48h plan
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, standing: DigitalBrain.Access.Standing.Owner);
        var inbox = await neuron.Read();
        var pending = Assert.Single(inbox.Pending);
        Assert.Equal(TimeSpan.FromHours(48), pending.Plan.Expiry);

        await neuron.Resolve("cf-pr-human", approve: true);

        var outcome = await neuron.Outcome("cf-pr-human");
        Assert.NotNull(outcome);
        Assert.Equal(ConfirmationOutcome.Approved, outcome.Outcome);
        Assert.Empty((await neuron.Read()).Pending);
    }

    [Fact]
    public async Task Withdraw_OnlyRaiserOrDirectPersonMayWithdraw()
    {
        var brain = new BrainId("b1");
        var context = new FakeNeuronContext(new NeuronId(brain, "runtime.confirmations", "confirmations"));
        var raiserNeuron = new NeuronId(brain, "flow.feature-pr", "run-1");
        var otherNeuron = new NeuronId(brain, "app.rogue", "main");
        var alice = new DigitalBrain.Access.Actor.Person("alice", "acc-1");
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: raiserNeuron);

        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, context);

        var plan = Plan("cf-withdraw-guard") with { RequiresPerson = true };
        Assert.Null(await neuron.Request(plan));

        // Unrelated neuron/agent cannot withdraw
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: otherNeuron);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Withdraw("cf-withdraw-guard"));

        context.Caller = new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Agent(alice), brain);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Withdraw("cf-withdraw-guard"));

        context.Caller = null;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Withdraw("cf-withdraw-guard"));
        Assert.Null(await neuron.Outcome("cf-withdraw-guard"));

        // Original raiser CAN withdraw
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: raiserNeuron);
        await neuron.Withdraw("cf-withdraw-guard");

        var outcome = await neuron.Outcome("cf-withdraw-guard");
        Assert.NotNull(outcome);
        Assert.Equal(ConfirmationOutcome.Denied, outcome.Outcome);
        Assert.Equal(ConfirmationDenyReason.PlanInvalid, outcome.Reason);
    }

    [Fact]
    public async Task Request_RelayedCallerWithoutRequiresPerson_CapsExpiryAtDefaultExpiry()
    {
        var brain = new BrainId("b1");
        var context = new FakeNeuronContext(new NeuronId(brain, "runtime.confirmations", "confirmations"));
        var raiserNeuron = new NeuronId(brain, "flow.feature-pr", "run-1");
        var alice = new DigitalBrain.Access.Actor.Person("alice", "acc-1");
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: raiserNeuron);

        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, context);

        var plan = Plan("cf-relayed-cap") with
        {
            RequiresPerson = false,
            Expiry = TimeSpan.FromHours(48),
        };
        Assert.Null(await neuron.Request(plan));

        var pending = Assert.Single((await neuron.Read()).Pending);
        Assert.Equal(ConfirmationRules.DefaultExpiry, pending.Plan.Expiry);
    }

    [Fact]
    public async Task Request_StartsDurableExpiryReminder_AndStopsWhenCleared()
    {
        var brain = new BrainId("b1");
        var context = new FakeNeuronContext(new NeuronId(brain, "runtime.confirmations", "confirmations"));
        context.Caller = new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Person("alice", "acc-1"), brain);
        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, context);
        context.Reminders.Target = neuron;

        var plan = Plan("cf-durable-exp") with { Expiry = TimeSpan.FromMinutes(1) };
        Assert.Null(await neuron.Request(plan));

        var reminders = await context.Reminders.Names();
        var expiryReminder = Assert.Single(reminders);

        context.Clock.Advance(TimeSpan.FromMinutes(2));
        await context.Reminders.Fire(expiryReminder, TestContext.Current.CancellationToken);

        var outcome = await neuron.Outcome("cf-durable-exp");
        Assert.NotNull(outcome);
        Assert.Equal(ConfirmationOutcome.Expired, outcome.Outcome);
        Assert.Empty(await context.Reminders.Names());
    }
}
