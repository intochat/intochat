using DigitalBrain.Kernel;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using OS = DigitalBrain.Testing.TestOS;

namespace DigitalBrain.Testing.Tests.Unit.Host;

internal static class HsSource
{
    internal const string Key = "Me.HostBudget";

    internal const string Budget = """
        namespace Me.HostBudget;

        [Signal("hs.charging")]
        public sealed record Charging(decimal Amount) : Signal;

        [Signal("hs.week-rolled")]
        public sealed record WeekRolled(DateOnly Week) : Signal;

        [Signal("hs.report-ready")]
        public sealed record ReportReady(DateOnly Week, decimal Spent) : Signal;

        [State("hs.week")]
        public sealed record WeekSpend(DateOnly Week = default, decimal Spent = 0)
        {
            public WeekSpend() : this(default, 0) { }
        }

        public static class Budget
        {
            [Synapse(typeof(Charging), "hs.week")]
            public static WeekSpend WeeklyCap(Charging s, WeekSpend t) =>
                t with { Spent = t.Spent + s.Amount };

            [Synapse(typeof(WeekRolled), "hs.week")]
            public static Reaction<WeekSpend> NewWeek(WeekRolled s, WeekSpend t) =>
                Reaction<WeekSpend>.Of(new WeekSpend(s.Week, 0), new ReportReady(t.Week, t.Spent));

            [Synapse("hs.week")]
            public static View Show(WeekSpend t) =>
                new("This week", new Column([new StatCardNode("spent", "Spent", $"{t.Spent} of 300")]));
        }
        """;

    internal static readonly string Cap200 = Budget.Replace("Spent = t.Spent + s.Amount", "Spent = t.Spent + s.Amount * 2", StringComparison.Ordinal);

    internal static readonly string WithDailySchedule = Budget.Replace(
        "[Synapse(\"hs.week\")]",
        "[Synapse(typeof(DigitalBrain.Time.Tick), \"hs.week\", Every = \"07:00\")]\n    public static WeekSpend MorningCheck(DigitalBrain.Time.Tick t, WeekSpend w) => w;\n\n    [Synapse(\"hs.week\")]",
        StringComparison.Ordinal);

    internal static readonly string WithEveningSchedule = WithDailySchedule.Replace("07:00", "19:00", StringComparison.Ordinal);

    internal static readonly string Broken = Budget.Replace("t.Spent + s.Amount", "t.Spent +", StringComparison.Ordinal);

    internal static readonly string Rival = Budget.Replace("Me.HostBudget", "Me.Rival", StringComparison.Ordinal)
        .Replace("\"hs.charging\"", "\"hs.rival-charging\"", StringComparison.Ordinal)
        .Replace("\"hs.week-rolled\"", "\"hs.rival-rolled\"", StringComparison.Ordinal)
        .Replace("\"hs.report-ready\"", "\"hs.rival-report\"", StringComparison.Ordinal);

    internal static SynapseSource Of(string text, string key = Key) =>
        new(key, new Dictionary<string, string> { ["Budget.cs"] = text }, null);
}

public interface IHsPayments
{
    Task Charge(decimal amount);
}

[Neuron("hs.payments")]
public sealed class HsPayments(ISynapseCatalogSource? catalogSource = null, UnitResolver? resolver = null) : Neuron<HsPayments.Count>, IHsPayments
{
    public async Task Charge(decimal amount)
    {
        Type? type = null;
        if (resolver is not null)
        {
            using var handle = await resolver.Resolve(Id.Brain, "hs.week", UnitView.Live, CancellationToken.None).ConfigureAwait(true);
            type = handle?.Catalog.For("hs.week").FirstOrDefault(d => d.Kind == SynapseKind.Reaction && d.Signal != typeof(DigitalBrain.Time.Tick))?.Signal;
        }
        type ??= (catalogSource ?? throw new InvalidOperationException("no catalog"))
            .Static.For("hs.week").First(d => d.Kind == SynapseKind.Reaction && d.Signal != typeof(DigitalBrain.Time.Tick)).Signal!;
        await Save(State with { N = State.N + 1 }, (Signal)Activator.CreateInstance(type, amount)!);
    }

    public sealed record Count
    {
        public int N { get; init; }
    }
}

[CollectionDefinition(AlcUnloadCollection.Name, DisableParallelization = true)]
public sealed class AlcUnloadCollection
{
    public const string Name = "AlcUnload";
}

internal static class SynapseHostHarness
{
    private static readonly TimeSpan UnloadBudget = TimeSpan.FromSeconds(30);

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> None =>
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    internal static OS Start() => OS.Local().Register<HsPayments>();

    internal static BrainId Brain(string name) => NeuronId.Parse($"{name}/x/y").Brain;

    internal static IHsPayments Pay(OS os, string brain) => os.Get<IHsPayments>(NeuronId.Parse($"{brain}/hs.payments/p"));

    internal static async Task<decimal> Spent(OS os, string brain)
    {
        var state = await ((IBrainObserver)os).State(NeuronId.Parse($"{brain}/hs.week/default"), Ct);
        return state!.Value.GetProperty("spent").GetDecimal();
    }

    internal static Task CollectAsync(IUnitLoader loader) =>
        AsyncWait.EventuallyAsync(() =>
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            return loader.Lingering().Count == 0;
        }, UnloadBudget, ct: Ct);

    internal static async Task<DeployOutcome> DeployApproved(OS os, string brain)
    {
        var outcome = await os.Synapses.Deploy(Brain(brain), HsSource.Of(HsSource.Budget), None, Ct);
        Assert.Equal(DeployStatus.Deployed, outcome.Status);
        Assert.Equal(InstallStatus.Pending, outcome.Installs["hs.week"].Status);
        await os.Confirmations.Approve(outcome.Installs["hs.week"].Reason!);
        await os.Idle();
        return outcome;
    }
}
