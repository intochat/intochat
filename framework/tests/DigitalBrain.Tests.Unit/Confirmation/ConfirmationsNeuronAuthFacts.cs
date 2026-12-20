using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Confirmation;

public sealed class ConfirmationsNeuronAuthFacts
{
    [DigitalBrain.Access.OwnerSurface]
    private sealed class SurfaceScreen;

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
        Assert.Null(await neuron.Request(ConfirmationsNeuronFacts.Plan("cf-owner")));

        foreach (var caller in NonOwnerCallers(edge, brain))
        {
            context.Caller = caller;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-owner", approve: true));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.ResolveOption("cf-owner", 0));
        }

        await AssertAgentDeniesAndOwnerApprovesAsync(context, neuron, edge, owner, brain);
    }

    private static DigitalBrain.Access.Caller[] NonOwnerCallers(DigitalBrain.Access.EdgeAuthority edge, BrainId brain) =>
    [
        TestCallers.Stand(edge.Person("bob", "acc-2", brain), DigitalBrain.Access.Standing.Member),
        TestCallers.With(edge.Person("alice", "acc-1", brain), DigitalBrain.Access.Standing.Owner, DigitalBrain.Access.Agency.Delegated.Undeclared("flow")),
        edge.VerifiedRemotePerson("alice", "acc-1", brain),
        edge.Person("alice", "acc-1", brain),
        TestCallers.Stand(edge.Person("alice", "acc-1", new BrainId("b2")), DigitalBrain.Access.Standing.Owner),
        TestCallers.Stand(edge.Person("alice", "acc-1", brain, "conv-1"), DigitalBrain.Access.Standing.Owner),
        TestCallers.Stand(edge.Person("alice", "acc-1", brain, "mcp"), DigitalBrain.Access.Standing.Owner),
        TestCallers.Stand(edge.Person(DigitalBrain.Capabilities.AppPrincipal.Id("b1/apps/notes"), "acc-1", brain), DigitalBrain.Access.Standing.Owner),
    ];

    private static async Task AssertAgentDeniesAndOwnerApprovesAsync(
        FakeNeuronContext context,
        ConfirmationsNeuron neuron,
        DigitalBrain.Access.EdgeAuthority edge,
        DigitalBrain.Access.Caller owner,
        BrainId brain)
    {
        context.Caller = owner;
        Assert.Null(await neuron.Outcome("cf-owner"));

        context.Caller = TestCallers.Stand(edge.Agent(new DigitalBrain.Access.Actor.Person("alice", "acc-1"), brain, "mcp"), DigitalBrain.Access.Standing.Owner);
        await neuron.Resolve("cf-owner", approve: true);
        context.Caller = owner;
        Assert.Equal(ConfirmationOutcome.Denied, (await neuron.Outcome("cf-owner"))!.Outcome);

        Assert.Null(await neuron.Request(ConfirmationsNeuronFacts.Plan("cf-owner-2")));
        await neuron.Resolve("cf-owner-2", approve: true);
        Assert.Equal(ConfirmationOutcome.Approved, (await neuron.Outcome("cf-owner-2"))!.Outcome);

        Assert.Null(await neuron.Request(ConfirmationsNeuronFacts.Plan("cf-owner-3")));
        context.Caller = TestCallers.Hop(owner, new NeuronId(brain, "app.surface", "default"), typeof(SurfaceScreen));
        Assert.IsType<DigitalBrain.Access.Agency.OwnerSurface>(context.Caller.Agency);
        await neuron.Resolve("cf-owner-3", approve: true);
        context.Caller = owner;
        Assert.Equal(ConfirmationOutcome.Approved, (await neuron.Outcome("cf-owner-3"))!.Outcome);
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
        var plan = ConfirmationsNeuronFacts.Plan("cf-pr-human") with
        {
            RequiresPerson = true,
            Kind = "pr-approval",
            Subject = "repo#42",
            Expiry = TimeSpan.FromHours(48),
        };
        Assert.Null(await neuron.Request(plan));

        await AssertRefusedWithoutPoisonAsync(context, neuron, alice, brain, raiserNeuron);

        context.Caller = new DigitalBrain.Access.Caller(alice, brain, standing: DigitalBrain.Access.Standing.Owner);
        var pending = Assert.Single((await neuron.Read()).Pending);
        Assert.Equal(TimeSpan.FromHours(48), pending.Plan.Expiry);

        await neuron.Resolve("cf-pr-human", approve: true);
        Assert.Equal(ConfirmationOutcome.Approved, (await neuron.Outcome("cf-pr-human"))!.Outcome);
        Assert.Empty((await neuron.Read()).Pending);
    }

    private static async Task AssertRefusedWithoutPoisonAsync(
        FakeNeuronContext context,
        ConfirmationsNeuron neuron,
        DigitalBrain.Access.Actor.Person alice,
        BrainId brain,
        NeuronId raiserNeuron)
    {
        context.Caller = null;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Read());
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: raiserNeuron);
        Assert.Null(await neuron.Outcome("cf-pr-human"));
        Assert.Single((await neuron.Read()).Pending);

        context.Caller = new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Agent(alice), brain);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: false));
        Assert.Null(await neuron.Outcome("cf-pr-human"));
        Assert.Single((await neuron.Read()).Pending);

        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: raiserNeuron);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: true));
        context.Caller = new DigitalBrain.Access.Caller(alice, brain, conversation: "conv-1");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Resolve("cf-pr-human", approve: true));
        Assert.Null(await neuron.Outcome("cf-pr-human"));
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
        Assert.Null(await neuron.Request(ConfirmationsNeuronFacts.Plan("cf-withdraw-guard") with { RequiresPerson = true }));

        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: otherNeuron);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Withdraw("cf-withdraw-guard"));
        context.Caller = new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Agent(alice), brain);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Withdraw("cf-withdraw-guard"));
        context.Caller = null;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => neuron.Withdraw("cf-withdraw-guard"));
        Assert.Null(await neuron.Outcome("cf-withdraw-guard"));

        context.Caller = new DigitalBrain.Access.Caller(alice, brain, via: raiserNeuron);
        await neuron.Withdraw("cf-withdraw-guard");
        var outcome = await neuron.Outcome("cf-withdraw-guard");
        Assert.NotNull(outcome);
        Assert.Equal((ConfirmationOutcome.Denied, ConfirmationDenyReason.PlanInvalid), (outcome.Outcome, outcome.Reason));
    }
}
