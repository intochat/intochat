using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.Units;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Framework.Tests.E2E.GeneratedSource;

public interface IGsPayments
{
    Task Charge(decimal amount);
}

[Neuron("gs.payments")]
public sealed class GsPayments(ISynapseCatalogSource? source = null, UnitResolver? resolver = null) : Neuron<GsPayments.Count>, IGsPayments
{
    public async Task Charge(decimal amount)
    {
        Type? type = null;
        if (resolver is not null)
        {
            using var handle = await resolver.Resolve(Id.Brain, WeeklyCapSource.Week, UnitView.Live, CancellationToken.None).ConfigureAwait(true);
            type = handle?.Catalog.For(WeeklyCapSource.Week).FirstOrDefault(d => d.Kind == SynapseKind.Reaction && d.Signal != typeof(DigitalBrain.Time.Tick))?.Signal;
        }
        type ??= source?.Static.For(WeeklyCapSource.Week).FirstOrDefault(d => d.Kind == SynapseKind.Reaction && d.Signal != typeof(DigitalBrain.Time.Tick))?.Signal
            ?? throw new InvalidOperationException("no reaction is installed");
        await Save(State with { N = State.N + 1 }, (Signal)Activator.CreateInstance(type, amount)!).ConfigureAwait(true);
    }

    public sealed record Count
    {
        public int N { get; init; }
    }
}

public sealed class GeneratedSourceFacts
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> None = new Dictionary<string, IReadOnlyDictionary<string, string>>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly BrainId Brain = NeuronId.Parse("gs/x/y").Brain;

    private static OS Start() => OS.Local().Register<GsPayments>();

    private static IGsPayments Pay(OS os) => os.Get<IGsPayments>(NeuronId.Parse("gs/gs.payments/p"));

    private static SynapseSource Of(string text) =>
        new(WeeklyCapSource.Key, new Dictionary<string, string> { ["Budget.cs"] = text }, null);

    private static async Task<DeployOutcome> DeployApproved(OS os)
    {
        var outcome = await os.Synapses.Deploy(Brain, Of(WeeklyCapSource.Budget), None, Ct);
        Assert.Equal(DeployStatus.Deployed, outcome.Status);
        Assert.Equal(InstallStatus.Pending, outcome.Installs[WeeklyCapSource.Week].Status);
        await os.Confirmations.Approve(outcome.Installs[WeeklyCapSource.Week].Reason!);
        await os.Idle();
        return outcome;
    }

    private static async Task<decimal> Spent(OS os)
    {
        var state = await ((IBrainObserver)os).State(NeuronId.Parse("gs/gs.week/default"), Ct);
        return state!.Value.GetProperty("spent").GetDecimal();
    }

    private static readonly TimeSpan UnloadBudget = TimeSpan.FromSeconds(30);

    private static async Task Collect(IUnitLoader loader, CancellationToken ct)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (loader.Lingering().Count > 0 && System.Diagnostics.Stopwatch.GetElapsedTime(start) < UnloadBudget)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            await Task.Delay(10, ct);
        }
    }

    [Fact]
    public async Task ThePromiseHoldsFromTextToExecution()
    {
        await using var os = Start();
        using var platform = os.Edge.EnterKernel(BrainId.Kernel);
        await DeployApproved(os);
        var pay = Pay(os);

        await pay.Charge(120m);
        await pay.Charge(100m);
        await pay.Charge(70m);
        await os.Idle();

        Assert.Equal(290m, await Spent(os));
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task ANeedNeutralEditLandsWithoutAsking()
    {
        await using var os = Start();
        using var platform = os.Edge.EnterKernel(BrainId.Kernel);
        await DeployApproved(os);
        var asked = os.Confirmations.Requested.Count;

        var update = await os.Synapses.Deploy(Brain, Of(WeeklyCapSource.Cap200), None, Ct);
        await os.Idle();

        Assert.Equal(DeployStatus.Deployed, update.Status);
        Assert.Equal(asked, os.Confirmations.Requested.Count);
        await Pay(os).Charge(50m);
        await os.Idle();
        Assert.Equal(100m, await Spent(os));
        await Collect(os.Loader, Ct);
        Assert.Empty(os.Loader.Lingering());
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task ANewNeedAsksAgainWithTheNewSentence()
    {
        await using var os = Start();
        using var platform = os.Edge.EnterKernel(BrainId.Kernel);
        await DeployApproved(os);
        var asked = os.Confirmations.Requested.Count;

        var update = await os.Synapses.Deploy(Brain, Of(WeeklyCapSource.WithDailySchedule), None, Ct);
        await os.Idle();

        Assert.Equal(DeployStatus.Staged, update.Status);
        Assert.Equal(asked + 1, os.Confirmations.Requested.Count);
        var prompt = Assert.Single(os.Confirmations.Waiting);
        Assert.Contains("07:00 UTC", prompt.Plan.Body, StringComparison.Ordinal);

        await os.Confirmations.Approve(prompt.PlanId);
        await os.Idle();

        var listed = Assert.Single(await os.Synapses.List(Brain, Ct));
        Assert.Equal((DeployStatus.Deployed, update.Hash), (listed.Status, listed.Hash));
        Assert.NotEmpty(os.Catalog.NeedsOf(WeeklyCapSource.Week).Schedules);
        await Collect(os.Loader, Ct);
        Assert.Empty(os.Loader.Lingering());
        Assert.Empty(os.Failures);
    }

    [Fact]
    public async Task RetireFreesEverything()
    {
        await using var os = Start();
        using var platform = os.Edge.EnterKernel(BrainId.Kernel);
        var first = await DeployApproved(os);

        var retired = await os.Synapses.Retire(Brain, WeeklyCapSource.Key, Ct);
        await os.Idle();

        Assert.Equal((DeployStatus.Retired, first.Hash), (retired.Status, retired.Hash));
        Assert.False(os.Catalog.States.ContainsKey(WeeklyCapSource.Week));
        Assert.Empty(os.Catalog.For(WeeklyCapSource.Week));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Pay(os).Charge(350m));
        await Collect(os.Loader, Ct);
        Assert.Empty(os.Loader.Lingering());
        Assert.Empty(os.Failures);
    }
}
