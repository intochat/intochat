using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.Capabilities.Storage;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Confirmation;

[NeuronAlias("test.confirmer")]
public interface IConfirmer
{
    Task<string> Delete(string item);
    Task<string> Ask(string planId, bool destructive);
    Task Relay(string planId);
    Task<ConfirmationResult> AskPlan(ConfirmationPlan plan);
}

[Neuron("test.confirmer")]
public sealed class ConfirmerNeuron(IOperations operations, IConfirmations confirmations) : Neuron, IConfirmer
{
    public async Task<string> Delete(string item)
    {
        var operation = (FakeOperation)await operations.Start(WritePlan.Delete(new ItemId(item)), CancellationToken.None);
        return await operation.Completion switch
        {
            OperationResult.Failed failed => "failed:" + failed.Code,
            var other => other.GetType().Name.ToLowerInvariant(),
        };
    }

    public async Task<string> Ask(string planId, bool destructive)
    {
        var result = await confirmations.Confirm(ConfirmationFacts.Plan(planId, destructive), CancellationToken.None);
        return $"{result.Outcome}:{result.Reason}:{result.Skipped}";
    }

    public Task Relay(string planId) => confirmations.Resolve(planId, approve: true, CancellationToken.None);

    public Task<ConfirmationResult> AskPlan(ConfirmationPlan plan) => confirmations.Confirm(plan, CancellationToken.None);
}

public sealed class ConfirmationFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static ConfirmationPlan Plan(string id, bool destructive)
        => new(id, destructive ? ConfirmationAction.Delete : ConfirmationAction.Rename, destructive, "Delete a.txt?", "This removes a.txt from Drive. You cannot undo this.", "Delete", "Keep", "a.txt");

    internal static async Task<ConfirmationRequested> Waiting(TestConfirmations confirmations, string id)
        => (await AsyncWait.ForValueAsync(
            () => Task.FromResult(confirmations.Waiting.FirstOrDefault(pending => pending.PlanId == id)),
            found => found is not null,
            message: $"Plan {id} was never asked.",
            ct: Ct))!;

    [Fact]
    public async Task The_policy_has_exactly_always_destructive_only_never_and_defaults_to_destructive_only()
    {
        Assert.Equal(["DestructiveOnly", "Always", "Never"], Enum.GetNames<ConfirmationPolicy>());
        Assert.Equal(ConfirmationPolicy.DestructiveOnly, default);
        await using var os = OS.Local();
        Assert.Equal(ConfirmationPolicy.DestructiveOnly, os.Confirmations.Policy);
        Assert.Equal(TimeSpan.FromMinutes(5), Plan("p", true).Expiry);
    }

    [Fact]
    public async Task Destructive_only_approves_a_non_destructive_plan_without_asking_and_audits_it_skipped()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local();
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var outcome = await confirmer.Ask("p1", destructive: false);

        Assert.Equal("Approved:None:True", outcome);
        Assert.Empty(os.Confirmations.Requested);
        var audit = Assert.Single(os.Confirmations.Audit);
        Assert.True(audit.Skipped);
        Assert.Equal(PrincipalKind.App, audit.Requester.Kind);
    }

    [Fact]
    public async Task Never_approves_even_a_destructive_plan_and_still_writes_the_audit_signal()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local();
        os.Confirmations.Policy = ConfirmationPolicy.Never;
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var outcome = await confirmer.Ask("p2", destructive: true);

        Assert.Equal("Approved:None:True", outcome);
        var audit = Assert.Single(os.Confirmations.Audit);
        Assert.Equal((ConfirmationOutcome.Approved, true, ConfirmationPolicy.Never), (audit.Outcome, audit.Skipped, audit.Policy));
    }

    [Fact]
    public async Task Always_asks_even_a_non_destructive_plan_and_waits_for_a_person()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Confirmations.Policy = ConfirmationPolicy.Always;
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p3", destructive: false);
        var request = await Waiting(os.Confirmations, "p3");
        Assert.False(asked.IsCompleted);
        Assert.Equal((PrincipalKind.App, ConfirmationPolicy.Always), (request.Requester.Kind, request.Policy));

        await os.Confirmations.Approve("p3");

        Assert.Equal("Approved:None:False", await asked);
        var signals = await os.Journal(new BrainId("ada")).Read(IConfirmationRequests.Of(new BrainId("ada")), 0, SignalPage.MaxLimit, Ct);
        Assert.IsType<ConfirmationRequested>(signals.Signals[0].Signal);
        var resolved = Assert.IsType<ConfirmationResolved>(signals.Signals[1].Signal);
        Assert.Equal(("p3", ConfirmationPrincipal.Person("person")), (resolved.PlanId, resolved.Approver));
    }

    [Fact]
    public async Task An_app_or_agent_approving_is_denied_self_approval()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Register<ConfirmerNeuron>();
        var confirmer = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "c"));

        var asked = confirmer.Ask("p4", destructive: true);
        await Waiting(os.Confirmations, "p4");

        os.Confirmations.Current = ConfirmationPrincipal.Agent("agent-7");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => os.Confirmations.Approve("p4"));
        Assert.False(asked.IsCompleted);
        Assert.Empty(os.Confirmations.Audit);

        os.Confirmations.Current = ConfirmationPrincipal.Person("person");
        await os.Confirmations.Deny("p4");
        Assert.Equal("Denied:ByPerson:False", await asked);
        Assert.Equal(PrincipalKind.Person, Assert.Single(os.Confirmations.Audit).Approver!.Kind);
    }

    [Fact]
    public async Task An_app_relaying_resolve_itself_is_denied_self_approval()
    {
        using var app = TestStamp.App("ada", "test.confirmer");
        await using var os = OS.Local(options => options.CallTimeout = TimeSpan.FromHours(1));
        os.Register<ConfirmerNeuron>();
        var asker = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "asker"));
        var relay = os.Get<IConfirmer>(new NeuronId(new BrainId("ada"), "test.confirmer", "relay"));

        var asked = asker.Ask("p10", destructive: true);
        await Waiting(os.Confirmations, "p10");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => relay.Relay("p10"));
        Assert.False(asked.IsCompleted);
        Assert.Empty(os.Confirmations.Audit);

        await os.Confirmations.Deny("p10");
        Assert.Equal("Denied:ByPerson:False", await asked);
        Assert.Equal(PrincipalKind.Person, Assert.Single(os.Confirmations.Audit).Approver!.Kind);
    }
}
