using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Confirmation;

public sealed class ConfirmationsNeuronFacts
{
    internal static ConfirmationPlan Plan(string id = "cf-1") =>
        new(id, ConfirmationAction.Delete, true, "Title", "Body", "Yes", "No", "Target")
        {
            Expiry = TimeSpan.FromMinutes(2),
        };

    [Fact]
    public async Task RequestAndOutcomeWorkflow()
    {
        var context = new FakeNeuronContext(new NeuronId(new BrainId("b1"), "runtime.confirmations", "confirmations"));
        context.Caller = new DigitalBrain.Access.Caller(new DigitalBrain.Access.Actor.Person("alice", "acc-1"), new BrainId("b1"), standing: DigitalBrain.Access.Standing.Owner);
        var neuron = new ConfirmationsNeuron();
        NeuronAttachment.Attach(neuron, context);

        var plan = Plan("cf-workflow");
        Assert.Null(await neuron.Request(plan));

        var inbox = await neuron.Read();
        Assert.Single(inbox.Pending);
        Assert.Equal("cf-workflow", inbox.Pending[0].Plan.Id);
        Assert.Null(await neuron.Outcome("cf-workflow"));

        await neuron.Resolve("cf-workflow", approve: true);

        var outcome = await neuron.Outcome("cf-workflow");
        Assert.NotNull(outcome);
        Assert.Equal(ConfirmationOutcome.Approved, outcome.Outcome);
    }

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

        await neuron.Request(Plan("cf-withdraw"));
        await neuron.Withdraw("cf-withdraw");

        var outcome = await neuron.Outcome("cf-withdraw");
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

        var plan = Plan("cf-relayed-cap") with { RequiresPerson = false, Expiry = TimeSpan.FromHours(48) };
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

        var expiryReminder = Assert.Single(await context.Reminders.Names());

        context.Clock.Advance(TimeSpan.FromMinutes(2));
        await context.Reminders.Fire(expiryReminder, TestContext.Current.CancellationToken);

        var outcome = await neuron.Outcome("cf-durable-exp");
        Assert.NotNull(outcome);
        Assert.Equal(ConfirmationOutcome.Expired, outcome.Outcome);
        Assert.Empty(await context.Reminders.Names());
    }
}
