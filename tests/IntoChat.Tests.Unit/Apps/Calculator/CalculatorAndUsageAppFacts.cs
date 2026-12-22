using IntoChat.UI;
using DigitalBrain;
using IntoChat.Testing;
using IntoChat.Apps.Usage;
using IntoChat.Modules.Apps;

namespace IntoChat.Apps.Tests.Unit.Calculator;

[IntoChat.Neurons.Neuron("ui.compute"), IntoChat.Neurons.StatelessNeuron]
public sealed class FakeComputeNeuron : IntoChat.Neurons.Neuron, IntoChat.Modules.Flutter.Compute.ICompute
{
    public static long Spent { get; set; }
    public static long Budget { get; set; } = IntoChat.Modules.Flutter.Compute.ComputeState.DefaultMonthlyBudgetMicros;
    public static List<IntoChat.Modules.Flutter.Compute.ComputeRow> Rows { get; } = [];

    public static void Reset()
    {
        Spent = 0;
        Budget = IntoChat.Modules.Flutter.Compute.ComputeState.DefaultMonthlyBudgetMicros;
        Rows.Clear();
    }

    public Task<IntoChat.Modules.Flutter.Compute.ComputeState> Read()
        => Task.FromResult(new IntoChat.Modules.Flutter.Compute.ComputeState(Spent, DateTimeOffset.UtcNow, [.. Rows], Budget));

    public Task<IntoChat.Modules.Flutter.Compute.ComputeState> Record(string key, long micros)
    {
        Spent += micros;
        Rows.Add(new IntoChat.Modules.Flutter.Compute.ComputeRow(key, micros, 1));
        return Read();
    }

    public Task<IntoChat.Modules.Flutter.Compute.ComputeState> SetBudget(long monthlyBudgetMicros)
    {
        Budget = monthlyBudgetMicros;
        return Read();
    }
}

public sealed class CalculatorAndUsageAppFacts
{
    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> UsageOperations
        => ScreenBaseline.Cases(typeof(UsageApp), os => os.RegisterCatalog());

    [Theory, MemberData(nameof(UsageOperations))]
    public Task UsageBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public async Task UsageScenariosPass()
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("test", "test", new BrainId("test")));
        await using var os = TestHost.Local();
        os.RegisterCatalog();
        os.Register(typeof(UsageApp).Assembly);
        var screen = os.Get<IScreen>(new NeuronId(new BrainId("test"), "app.usage", "default"));
        Assert.NotNull(await screen.Read());
    }

    [Fact]
    public async Task UsageAndSettingsCanUpdateMonthlyBudgetAndReactToComputeChanges()
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("local", "local", new BrainId("local")));
        FakeComputeNeuron.Reset();
        try
        {
            await using var os = TestHost.Local()
                .RegisterCatalog()
                .Register<FakeComputeNeuron>();
            var usage = await os.Install<UsageApp>();
            var settings = await os.Install<IntoChat.Apps.Settings.SettingsApp>();

            await usage.Request("set-budget", new UsageSetBudget(10_000_000L));
            Assert.Equal(10_000_000L, usage.App.State.MonthlyBudgetMicros);
            Assert.False(usage.App.State.BudgetExceeded);

            var compute = os.Get<IntoChat.Modules.Flutter.Compute.ICompute>(
                new DigitalBrain.NeuronId(new DigitalBrain.BrainId("local"), "ui.compute", "compute"));
            await compute.Record("ino/chat:gpt-5", 12_500_000L);
            await usage.Request("refresh", new UsageRefresh());

            Assert.Equal(12_500_000L, usage.App.State.SpentMicros);
            Assert.True(usage.App.State.BudgetExceeded);

            await settings.Request("set-budget", new IntoChat.Apps.Settings.SettingsSetBudget(200_000_000L));
            await usage.Request("refresh", new UsageRefresh());
            Assert.Equal(200_000_000L, usage.App.State.MonthlyBudgetMicros);
            Assert.False(usage.App.State.BudgetExceeded);

            // Zero clears the brain's explicit cap; the neuron resolves it to the deployment option (uncapped here).
            await usage.Request("set-budget", new UsageSetBudget(0L));
            Assert.Equal(0L, usage.App.State.MonthlyBudgetMicros);
            Assert.False(usage.App.State.BudgetExceeded);
        }
        finally
        {
            FakeComputeNeuron.Reset();
        }
    }

    [Fact]
    public async Task UsageDrawsItsSpendChartFromState()
    {
        using var person = IntoChat.Tests.TestEdge.Authority.Enter(IntoChat.Tests.TestEdge.Authority.Person("local", "local", new BrainId("local")));
        FakeComputeNeuron.Reset();
        try
        {
            await using var os = TestHost.Local()
                .RegisterCatalog()
                .Register<FakeComputeNeuron>();
            var usage = await os.Install<UsageApp>();
            Assert.Empty(Find<IntoChat.UI.Chart>(usage.App.Render().Root));

            var compute = os.Get<IntoChat.Modules.Flutter.Compute.ICompute>(
                new DigitalBrain.NeuronId(new DigitalBrain.BrainId("local"), "ui.compute", "compute"));
            await compute.Record("ino/chat:gpt-5", 12_500_000L);
            await compute.Record("creator/image", 1_250_000L);
            await usage.Request("refresh", new UsageRefresh());

            var root = usage.App.Render().Root;
            var chart = Assert.Single(Find<IntoChat.UI.Chart>(root));
            Assert.Equal("columns", chart.Kind);
            Assert.Equal("Spend by Surface (USD)", chart.Title);
            Assert.Equal([new IntoChat.UI.ChartPointNode("ino/chat:gpt-5", 12.5), new IntoChat.UI.ChartPointNode("creator/image", 1.25)], chart.Points);
            Assert.Equal("$", chart.Prefix);
            Assert.Equal("Compute", chart.From);
            Assert.Empty(Find<IntoChat.UI.NeuronRef>(root));
        }
        finally
        {
            FakeComputeNeuron.Reset();
        }
    }

    private static IEnumerable<T> Find<T>(object? value) where T : IntoChat.UI.Node => value switch
    {
        null or string => [],
        T match => [match, .. match.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => Find<T>(p.GetValue(match)))],
        System.Collections.IEnumerable items => items.Cast<object?>().SelectMany(Find<T>),
        IntoChat.UI.Node or IntoChat.UI.View => value.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => Find<T>(p.GetValue(value))),
        _ => [],
    };

    [Fact]
    public void TraceReaderRedactsExtendedSecretFormats()
    {
        var raw = "key=AIzaSyD1234567890abcdef1234567890 token=xoxb-1234567890-abcdef123456 uri=vault://OPENAI_API_KEY";
        var redacted = IntoChat.Modules.Apps.Trace.TraceReaderNeuron.Redact(raw);
        Assert.DoesNotContain("AIzaSy", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("xoxb-", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("vault://OPENAI_API_KEY", redacted, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", redacted, StringComparison.Ordinal);
    }
}
