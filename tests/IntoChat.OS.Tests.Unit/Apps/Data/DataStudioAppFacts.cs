using DigitalBrain;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Data;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.Data;

public sealed class DataStudioAppFacts
{
    public static IEnumerable<TheoryDataRow<ScreenOperationCase>> DataStudioOperations
        => ScreenBaseline.Cases(
            typeof(DataStudioApp),
            os => os.RegisterCatalog().Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly));

    [Theory, MemberData(nameof(DataStudioOperations))]
    public Task DataStudioBaseline(ScreenOperationCase operation) => ScreenBaseline.RunAsync(operation);

    [Fact]
    public async Task DataStudioBddScenarioPasses()
    {
        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("test", "test", new BrainId("test")));
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.Register(typeof(DataStudioApp).Assembly);
        var screen = os.Get<IScreen>(new NeuronId(new BrainId("test"), "app.data", "default"));
        Assert.NotNull(await screen.Read());
    }

    [Fact]
    public void DataStudioButtonsCommandTheirOwnView()
    {
        var view = IntoChat.OS.UI.ScreenPreview.With(
            new DataStudioApp(Microsoft.Extensions.Logging.Abstractions.NullLogger<DataStudioApp>.Instance),
            app => app.Render());
        Assert.NotNull(view);

        var buttons = ExtractButtons(view).ToArray();
        Assert.NotEmpty(buttons);
        foreach (var button in buttons.Where(b => b.Command != null))
        {
            Assert.Equal(".", button.Command!.Target);
        }
    }

    [Fact]
    public void DataStudioCleanStateDecideRenderBehavior()
    {
        var initial = new DataStudioAppState();
        Assert.Equal("", initial.ActiveSource);
        Assert.Equal("bar", initial.ChartKind);

        var switched = DataStudioDecisions.DecideSwitchChart(initial, "line");
        Assert.Equal("line", switched.ChartKind);

        var points = new[] { new InoChartPoint("p1", "Stage 1", 1000) };
        var answer = Answer("Chart Title", ["Stage", "Amount"], [["Stage 1", "1000"]], "line", points, "neuron://local/data");
        var decided = DataStudioDecisions.DecideQueryResult(switched, "/work/test.csv", "SELECT Stage, Amount FROM /work/test.csv", "line", answer, ["/work/test.csv"], "local");

        Assert.Equal("/work/test.csv", decided.ActiveSource);
        Assert.Equal("Chart Title", decided.ChartTitle);
        Assert.Equal(1000, decided.Total);
        Assert.Single(decided.Rows);

        var rendered = DataStudioViewRenderer.Render(decided);
        Assert.Equal("Data Studio", rendered.Title);
    }

    // The chart is a `chart` data node drawn from the app's own state; no ui.chart neuron is mounted (step P-Data/Usage).
    [Theory]
    [InlineData("bar", "columns")]
    [InlineData("line", "line")]
    [InlineData("pie", "pie")]
    public void DataStudioDrawsItsChartFromState(string kind, string drawnKind)
    {
        var points = new[] { new InoChartPoint("p1", "Proposal", 271200), new InoChartPoint("p2", "Contract", 96000) };
        var answer = Answer("Pipeline", ["Stage", "Amount"], [["Proposal", "271200"], ["Contract", "96000"]], kind, points, "neuron://local/files/work/q4.csv#dataset");
        var state = DataStudioDecisions.DecideQueryResult(new DataStudioAppState(), "/work/q4.csv", "SELECT Stage, Amount FROM /work/q4.csv", kind, answer, ["/work/q4.csv"], "local");

        var root = DataStudioViewRenderer.Render(state).Root;

        var chart = Assert.Single(Find<Chart>(root));
        Assert.Equal(drawnKind, chart.Kind);
        Assert.Equal("Pipeline", chart.Title);
        Assert.Equal([new ChartPointNode("Proposal", 271200), new ChartPointNode("Contract", 96000)], chart.Points);
        Assert.Equal("", chart.Prefix);
        Assert.Equal("/work/q4.csv", chart.From);
        Assert.Equal("neuron://local/files/work/q4.csv#dataset", chart.SourceNeuronUri);
        Assert.Equal(367200, state.Total);
        Assert.Equal(183600, state.Average);
        Assert.DoesNotContain(Find<NeuronRef>(root), static mount => mount.Kind.StartsWith("ui.", StringComparison.Ordinal));
    }

    [Fact]
    public void DataStudioWithoutAQueryDrawsNoChart()
    {
        var root = DataStudioViewRenderer.Render(new DataStudioAppState()).Root;

        Assert.Empty(Find<Chart>(root));
        Assert.Empty(Find<NeuronRef>(root));
    }

    // Data Studio has no query engine of its own: what it shows is what the data door (IData) answers for the same query.
    [Fact]
    public async Task DataStudioShowsTheRowsTheDataDoorAnswers()
    {
        await using var os = WithSales();
        var data = await os.Install<DataStudioApp>();

        await data.Request("query", new DataStudioQuery("SELECT Region, Amount FROM sales.csv"));

        InoToolResult door;
        using (os.Edge.Enter(os.Edge.Person("local", "local", Local))) { door = await os.Get<IData>(new NeuronId(Local, "ino.data", IData.DefaultKey)).Query("SELECT Region, Amount FROM sales.csv"); }
        Assert.True(door.Ok, door.Text);
        Assert.Equal(door.Card!.Columns, data.App.State.Columns);
        Assert.Equal(door.Card.Rows, data.App.State.Rows);
        Assert.Equal(door.Card.ChartPoints, data.App.State.ChartPoints);
        Assert.Equal("/work/sales.csv", data.App.State.ActiveSource);
        Assert.Equal(2350, data.App.State.Total);
    }

    // A query naming "customers" is a query like any other: there is no demo Postgres source to route it to.
    [Fact]
    public async Task CustomersIsNotRoutedToADemoSource()
    {
        await using var os = WithSales();
        var data = await os.Install<DataStudioApp>();
        await data.Request("open", new DataStudioOpen("sales.csv"));

        await data.Request("query", new DataStudioQuery("SELECT Region, Amount FROM customers"));

        Assert.Equal("/work/sales.csv", data.App.State.ActiveSource);
        Assert.Empty(data.App.State.Rows);
        Assert.Contains("No dataset found", data.App.State.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain(data.App.State.WorkspaceDatasets, static d => d.Contains("postgres", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("/work/customers.csv", DataStudioDecisions.NormalizeSource("customers"));
    }

    // With no data door to call, Data Studio says so and shows no table.
    [Fact]
    public async Task DataStudioWithoutTheDataDoorShowsTheRefusal()
    {
        await using var os = TestOS.Local();
        var data = await os.Install<DataStudioApp>();

        await data.Request("query", new DataStudioQuery("SELECT Region, Amount FROM sales.csv"));

        Assert.Empty(data.App.State.Rows);
        Assert.Contains("data door", data.App.State.Summary, StringComparison.Ordinal);
    }

    private static readonly BrainId Local = new("local");

    private static TestOS WithSales()
    {
        var storage = new DigitalBrain.Testing.Conformance.Storage.InMemoryStorage("Workspace");
        storage.AddFile(storage.Root, "sales.csv", "Region,Amount\nNorth,1200\nSouth,800\nEast,350\n"u8.ToArray());
        var os = TestOS.Local();
        os.RegisterCatalog();
        os.With<DigitalBrain.Capabilities.Storage.IStorage>(BrainWorkspaceFiles.ConnectionKey(Local), storage);
        return os;
    }

    private static InoToolResult Answer(string title, string[] columns, string[][] rows, string kind, InoChartPoint[] points, string source)
        => new("Summary", new InoCard("table-1", "table", title, "Summary", source, "ready", Columns: columns, Rows: rows, ChartKind: kind, ChartPoints: points));

    private static IEnumerable<T> Find<T>(object? value) where T : Node => value switch
    {
        null or string => [],
        T match => [match, .. match.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => Find<T>(p.GetValue(match)))],
        System.Collections.IEnumerable items => items.Cast<object?>().SelectMany(Find<T>),
        Node or View => value.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => Find<T>(p.GetValue(value))),
        _ => [],
    };

    private static IEnumerable<Button> ExtractButtons(object? value) => value switch
    {
        null => [],
        Button btn => [btn],
        System.Collections.IEnumerable items => items.Cast<object?>().SelectMany(ExtractButtons),
        Node or View => value.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).SelectMany(p => ExtractButtons(p.GetValue(value))),
        _ => [],
    };
}
