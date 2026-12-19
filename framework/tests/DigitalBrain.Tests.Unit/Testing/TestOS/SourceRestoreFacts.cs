using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Host;

public sealed class SourceRestoreFacts
{
    internal static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> None => new Dictionary<string, IReadOnlyDictionary<string, string>>();
    internal static OS Start() => OS.Local().Register<HsPayments>().Register<SrPayments>();
    internal static BrainId Brain(string name) => NeuronId.Parse($"{name}/x/y").Brain;
    internal static IHsPayments Ask(OS os, string brain) => os.Get<IHsPayments>(NeuronId.Parse($"{brain}/sr.payments/p"));
    internal static ISources Sources(OS os, string brain) => os.Get<ISources>(NeuronId.Parse($"{brain}/synapse.sources/default"));

    internal static async Task<decimal> Spent(OS os, string brain)
    {
        var state = await ((IBrainObserver)os).State(NeuronId.Parse($"{brain}/hs.week/default"), Ct);
        return state!.Value.GetProperty("spent").GetDecimal();
    }

    internal static async Task<DeployOutcome> DeployApproved(OS os, string brain)
    {
        var outcome = await os.Synapses.Deploy(Brain(brain), HsSource.Of(HsSource.Budget), None, Ct);
        Assert.Equal(DeployStatus.Deployed, outcome.Status);
        await os.Confirmations.Approve(outcome.Installs["hs.week"].Reason!);
        await os.Idle();
        return outcome;
    }

    internal static async Task RestartAndTouch(OS os, string brain)
    {
        await os.Restart();
        await os.Activate(NeuronId.Parse($"{brain}/hs.week/default"));
    }

    [Fact]
    public async Task SourceDeploymentRestoreWithoutRecompileAndRetire()
    {
        await ADeployIsRecordedWithItsBytes();
        await AfterRestartTheFirstHitRestoresTheSource();
        await TheRestoredSourceIsNotCompiledAgain();
        await RetireRemovesTheRecord();
        await ARetiredAliasDoesNotKeepTheGatePathAsynchronous();
        await TryRestoreOfALiveAliasIsTrue();
    }

    private static async Task ADeployIsRecordedWithItsBytes()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var outcome = await DeployApproved(os, "sr1");
        var record = await os.Get<IUnitDeployment>(NeuronId.Parse($"sr1/synapse.deployment/{HsSource.Key}")).Build(outcome.Hash!, Ct);

        Assert.NotNull(record);
        Assert.Equal(outcome.Hash, record.Ref.Hash);
        Assert.NotEmpty(record.Image.Assembly);
        Assert.Equal(["hs.week"], record.Aliases);
        Assert.Equal(HsSource.Key, await Sources(os, "sr1").OwnerOf("hs.week", Ct));
    }

    private static async Task AfterRestartTheFirstHitRestoresTheSource()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        var outcome = await DeployApproved(os, "sr2");
        await Ask(os, "sr2").Charge(250m);
        await os.Idle();

        await RestartAndTouch(os, "sr2");
        await Ask(os, "sr2").Charge(100m);
        await os.Idle();

        Assert.Equal(350m, await Spent(os, "sr2"));
        var listed = Assert.Single(await os.Synapses.List(Brain("sr2"), Ct));
        Assert.Equal((DeployStatus.Deployed, outcome.Hash), (listed.Status, listed.Hash));
        Assert.Empty(os.Failures);
    }

    private static async Task TheRestoredSourceIsNotCompiledAgain()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        _ = await DeployApproved(os, "sr3");
        Assert.Equal(1, ((DigitalBrain.Runtime.Synapses.UnitDeployer)os.Synapses).Compiles);

        await RestartAndTouch(os, "sr3");
        Assert.Equal(0, ((DigitalBrain.Runtime.Synapses.UnitDeployer)os.Synapses).Compiles);
        using var handle = await os.Resolver.Resolve(Brain("sr3"), "hs.week", UnitView.Live, Ct);
        Assert.NotNull(handle);
    }

    private static async Task RetireRemovesTheRecord()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        _ = await DeployApproved(os, "sr4");

        Assert.Equal(DeployStatus.Retired, (await os.Synapses.Retire(Brain("sr4"), HsSource.Key, Ct)).Status);
        var deployment = os.Get<IUnitDeployment>(NeuronId.Parse($"sr4/synapse.deployment/{HsSource.Key}"));
        Assert.Null(await deployment.Ref(UnitView.Live, Ct));
        Assert.Null(await Sources(os, "sr4").OwnerOf("hs.week", Ct));
    }

    private static async Task ARetiredAliasDoesNotKeepTheGatePathAsynchronous()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        _ = await DeployApproved(os, "sr6");
        await os.Restart();

        Assert.Equal(DeployStatus.Retired, (await os.Synapses.Retire(Brain("sr6"), HsSource.Key, Ct)).Status);
        await os.Idle();
        await Ask(os, "sr6").Charge(1m).ContinueWith(_ => { }, Ct, TaskContinuationOptions.None, TaskScheduler.Default);
        await Ask(os, "sr6-other").Charge(1m).ContinueWith(_ => { }, Ct, TaskContinuationOptions.None, TaskScheduler.Default);
        await os.Idle();
        Assert.Null(await Sources(os, "sr6").OwnerOf("hs.week", Ct));
    }

    private static async Task TryRestoreOfALiveAliasIsTrue()
    {
        using var platform = TestStamp.Kernel();
        await using var os = Start();
        _ = await DeployApproved(os, "sr7");
        var emits = ((DigitalBrain.Runtime.Synapses.UnitDeployer)os.Synapses).Compiles;

        using var handle = await os.Resolver.Resolve(Brain("sr7"), "hs.week", UnitView.Live, Ct);
        Assert.NotNull(handle);
        Assert.Equal(emits, ((DigitalBrain.Runtime.Synapses.UnitDeployer)os.Synapses).Compiles);
    }
}

[Signal("sr.charge-asked")]
public sealed record ChargeAsked(decimal Amount) : Signal;

[Neuron("sr.payments")]
public sealed class SrPayments(ISynapseCatalogSource? catalogSource = null, UnitResolver? resolver = null) : Neuron<HsPayments.Count>, IHsPayments
{
    public async Task Charge(decimal amount)
    {
        await Save(State, new ChargeAsked(amount));
        Type? type = null;
        if (resolver is not null)
        {
            using var handle = await resolver.Resolve(Id.Brain, "hs.week", UnitView.Live, CancellationToken.None).ConfigureAwait(true);
            type = handle?.Catalog.For("hs.week").FirstOrDefault(d => d.Kind == SynapseKind.Reaction)?.Signal;
        }
        type ??= (catalogSource ?? throw new InvalidOperationException("no catalog"))
            .Static.For("hs.week").First(d => d.Kind == SynapseKind.Reaction).Signal!;
        await Save(State with { N = State.N + 1 }, (Signal)Activator.CreateInstance(type, amount)!);
    }
}
