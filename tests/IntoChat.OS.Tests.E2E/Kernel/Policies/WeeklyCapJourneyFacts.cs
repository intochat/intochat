using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Confirmation;
using DigitalBrain.Limits;
using DigitalBrain.Rules;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Kernel.Composition;
using IntoChat.OS.Kernel.Composition.Kernel;
using Orleans.Runtime;

namespace IntoChat.OS.Kernel.Tests.E2E.Policies;

[Collection(nameof(ProductHostCollection))]
public sealed class WeeklyCapJourneyFacts(ProductHostFixture fixture)
{
    private const string ExpectedRuleText =
        "Allow at most 300 USD of charges per week";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheWeeklyCapPromiseHoldsFromProposalToRefusedCharge()
    {
        var brain = fixture.NewBrain("weeklycap");
        using var stamp = StampPerson(brain);

        // 1. The person proposes the weekly cap -> Pending with Text "Allow at most 300 USD of charges per week"
        var outcome = await ProposeWeeklyCapAsync(brain);
        Assert.Equal(ProposalStatus.Pending, outcome.Status);
        Assert.Equal(ExpectedRuleText, outcome.Text);
        Assert.NotNull(outcome.RuleId);
        Assert.NotNull(outcome.PlanId);

        // 2. IConfirmationInbox.Read(): one Pending whose Plan.Body equals that text; Resolve(planId, true)
        var inbox = ConfirmationInbox(brain);
        await Until(async () => (await inbox.Read()).Pending.Length == 1, Ct);
        var pending = Assert.Single((await inbox.Read()).Pending);
        Assert.Equal(outcome.PlanId, pending.PlanId);
        Assert.Equal(ExpectedRuleText, pending.Plan.Body);

        RequestContext.Set(KernelInvocationSink.CallerKey, "");
        await inbox.Resolve(pending.PlanId, approve: true);

        // 3. The policies neuron lists the adopted rule
        await Until(async () => (await GetPoliciesAsync(brain)).Count == 1, Ct);
        var adopted = Assert.Single(await GetPoliciesAsync(brain));
        Assert.Equal(outcome.RuleId, adopted.Id);
        Assert.Equal(ExpectedRuleText, adopted.Text);

        // 4. Charge(120), (100), (70) succeed; Charge(20) throws RuleViolationException whose message contains the text
        var charges = Charges(brain);
        Assert.Equal(1, await charges.Charge(120m, Ct));
        Assert.Equal(2, await charges.Charge(100m, Ct));
        Assert.Equal(3, await charges.Charge(70m, Ct));

        var violation = await Assert.ThrowsAsync<RuleViolationException>(() => charges.Charge(20m, Ct));
        Assert.Contains(ExpectedRuleText, violation.Message, StringComparison.Ordinal);

        // 5. Retiring the rule -> Charge(20) succeeds
        await Policies(brain).Retire(outcome.RuleId, Ct);
        Assert.Empty(await GetPoliciesAsync(brain));

        Assert.Equal(4, await charges.Charge(20m, Ct));
    }

    [Fact]
    public async Task ADeniedPromiseChangesNothing()
    {
        var brain = fixture.NewBrain("deniedcap");
        using var stamp = StampPerson(brain);

        var outcome = await ProposeWeeklyCapAsync(brain);
        Assert.Equal(ProposalStatus.Pending, outcome.Status);
        Assert.NotNull(outcome.PlanId);

        var inbox = ConfirmationInbox(brain);
        await Until(async () => (await inbox.Read()).Pending.Length == 1, Ct);
        var pending = Assert.Single((await inbox.Read()).Pending);
        Assert.Equal(outcome.PlanId, pending.PlanId);

        RequestContext.Set(KernelInvocationSink.CallerKey, "");
        await inbox.Resolve(pending.PlanId, approve: false);

        await Until(async () => (await inbox.Read()).Pending.Length == 0 && await PoliciesPendingCountAsync(brain) == 0, Ct);
        Assert.Empty(await GetPoliciesAsync(brain));

        var charges = Charges(brain);
        Assert.Equal(1, await charges.Charge(350m, Ct));
    }

    [Fact]
    public async Task AnAppCanNeitherAdoptNorRetireAPromise()
    {
        var brain = fixture.NewBrain("appcap");
        using (StampPerson(brain))
        {
            var outcome = await ProposeWeeklyCapAsync(brain);
            var inbox = ConfirmationInbox(brain);
            await Until(async () => (await inbox.Read()).Pending.Length == 1, Ct);
            RequestContext.Set(KernelInvocationSink.CallerKey, "");
            await inbox.Resolve(outcome.PlanId!, approve: true);
            await Until(async () => (await GetPoliciesAsync(brain)).Count == 1, Ct);

            // An app acting for the person can neither retire the person's cap nor propose one in the person's name.
            var adopted = Assert.Single(await GetPoliciesAsync(brain));
            using (StampApp(brain, "spender"))
            {
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Policies(brain).Retire(adopted.Id, Ct));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => ProposeWeeklyCapAsync(brain));
            }
            Assert.Single(await GetPoliciesAsync(brain));
            Assert.Empty((await inbox.Read()).Pending);
        }

        // The cap still holds for the brain's own charges.
        using (StampPerson(brain))
        {
            var charges = Charges(brain);
            Assert.Equal(1, await charges.Charge(300m, Ct));
            await Assert.ThrowsAsync<RuleViolationException>(() => charges.Charge(1m, Ct));
        }
    }

    private async Task<int> PoliciesPendingCountAsync(string brain)
    {
        var grains = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IGrainFactory>(fixture.Services);
        var host = grains.GetGrain<INeuronHost>(GrainId.Create("neuron.host", IPolicies.Key(brain)));
        // The silo refuses a host call with no caller: the fact reads the state as the kernel of the brain.
        var edge = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<DigitalBrain.Access.EdgeAuthority>(fixture.Services);
        using var asKernel = edge.EnterKernel(new BrainId(brain));
        var state = await host.InspectState(Ct);
        return state is { } json && json.TryGetProperty("pending", out var pending)
            ? pending.GetArrayLength()
            : 0;
    }

    private IConfirmationInbox ConfirmationInbox(string brain)
        => SiloNeurons.Get<IConfirmationInbox>(
            fixture.Services,
            new NeuronId(new BrainId(brain), "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey));

    private ICharges Charges(string brain)
        => SiloNeurons.Get<ICharges>(
            fixture.Services,
            NeuronId.Parse(ICharges.Key(brain)));

    private IPolicies Policies(string brain)
        => SiloNeurons.Get<IPolicies>(fixture.Services, NeuronId.Parse(IPolicies.Key(brain)));

    private Task<IReadOnlyList<PolicyRule>> GetPoliciesAsync(string brain) => Policies(brain).List(Ct);

    // The weekly 300 USD cap on the declared charges action, as the person proposes it to the brain's policies neuron.
    private async Task<ProposalOutcome> ProposeWeeklyCapAsync(string brain)
    {
        var policies = Policies(brain);
        var declared = (await policies.Actions(Ct)).Single(action => action.Name == ChargesTestModule.Charges.Name);
        var rule = PolicyGrammar.Parse(Guid.NewGuid().ToString("N")[..12], declared.Name, "Sum", "Week", 300m, null, null, null, declared, TimeProvider.System);
        return await policies.Propose(rule, Ct);
    }

    private IDisposable StampPerson(string brain)
    {
        RequestContext.Set(KernelInvocationSink.CallerKey, "");
        return fixture.Edge.Enter(DigitalBrain.Testing.TestCallers.Stand(fixture.Edge.Person(brain, brain, new BrainId(brain)), DigitalBrain.Access.Standing.Owner));
    }

    private IDisposable StampApp(string brain, string app)
    {
        RequestContext.Set(KernelInvocationSink.CallerKey, "");
        return fixture.Edge.Enter(fixture.Edge.App(IntoChat.OS.Host.Primitives.AppRef.Of(new BrainId(brain), app).Key, new DigitalBrain.Access.Actor.Person(brain, brain), new BrainId(brain)));
    }

    private static async Task Until(Func<Task<bool>> predicate, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await predicate())
            {
                return;
            }

            await Task.Delay(25, ct);
        }

        Assert.True(await predicate(), "Timed out waiting for silo state convergence.");
    }
}
