using DigitalBrain;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Data;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.Data;

public sealed class DataStudioAppFacts
{
    [Fact]
    public async Task DataStudioBaselineBddAndButtonsSelfCommand()
    {
        foreach (var row in ScreenBaseline.Cases(typeof(DataStudioApp), os => os.RegisterCatalog().Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly)))
        {
            await ScreenBaseline.RunAsync(row.Data);
        }

        using var person = IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("test", "test", new BrainId("test")));
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(IntoChat.OS.Modules.UI.UiModule).Assembly);
        os.Register(typeof(DataStudioApp).Assembly);
        var screen = os.Get<IScreen>(new NeuronId(new BrainId("test"), "app.data", "default"));
        Assert.NotNull(await screen.Read());

        var view = IntoChat.OS.UI.ScreenPreview.With<DataStudioApp, View>(app => app.Render());
        Assert.NotNull(view);
        var buttons = ExtractButtons(view).ToArray();
        Assert.NotEmpty(buttons);
        foreach (var button in buttons.Where(b => b.Command != null))
        {
            Assert.Equal(".", button.Command!.Target);
        }
    }

    [Fact]
    public void DataStudioCleanStateDecideAndChartRendering()
    {
        var initial = new DataStudioAppState();
        Assert.Equal("", initial.ActiveSource);
        Assert.Equal("bar", initial.ChartKind);
        Assert.Empty(Find<Chart>(DataStudioViewRenderer.Render(initial).Root));
        Assert.Empty(Find<NeuronRef>(DataStudioViewRenderer.Render(initial).Root));

        var switched = DataStudioDecisions.DecideSwitchChart(initial, "line");
        Assert.Equal("line", switched.ChartKind);

        var points = new[] { new InoChartPoint("p1", "Proposal", 271200), new InoChartPoint("p2", "Contract", 96000) };
        foreach (var (kind, drawnKind) in new[] { ("bar", "columns"), ("line", "line"), ("pie", "pie") })
        {
            var answer = Answer("Pipeline", ["Stage", "Amount"], [["Proposal", "271200"], ["Contract", "96000"]], kind, points, "neuron://local/files/work/q4.csv#dataset");
            var state = DataStudioDecisions.DecideQueryResult(new DataStudioAppState(), "/work/q4.csv", "SELECT Stage, Amount FROM /work/q4.csv", kind, answer, ["/work/q4.csv"], "local");
            var root = DataStudioViewRenderer.Render(state).Root;
            var chart = Assert.Single(Find<Chart>(root));
            Assert.Equal(drawnKind, chart.Kind);
            Assert.Equal("Pipeline", chart.Title);
            Assert.Equal([new ChartPointNode("Proposal", 271200), new ChartPointNode("Contract", 96000)], chart.Points);
            Assert.Equal("/work/q4.csv", chart.From);
            Assert.Equal("neuron://local/files/work/q4.csv#dataset", chart.SourceNeuronUri);
            Assert.Equal(367200, state.Total);
            Assert.Equal(183600, state.Average);
            Assert.DoesNotContain(Find<NeuronRef>(root), static mount => mount.Kind.StartsWith("ui.", StringComparison.Ordinal));
        }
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
