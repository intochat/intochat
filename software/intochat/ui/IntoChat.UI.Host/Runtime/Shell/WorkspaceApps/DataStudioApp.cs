using System.Globalization;
using IntoChat.UI;
using IntoChat.UI.Host.Contracts.WorkspaceApps;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.WorkspaceApps;

[Signal("data-studio.query")]
public sealed partial record DataStudioQuerySignal(string Sql) : Signal;

[Signal("data-studio.import-csv")]
public sealed partial record DataStudioImportCsvSignal(string TableName, string CsvContent) : Signal;

[GenerateSerializer, Alias("app.data-studio.state")]
public sealed partial record DataStudioAppState(
    [property: Id(0)] string Sql,
    [property: Id(1)] string[] Columns,
    [property: Id(2)] string[][] Rows,
    [property: Id(3)] string Status)
{
    public DataStudioAppState() : this("SELECT * FROM metrics ORDER BY requests DESC LIMIT 10", [], [], "Ready.") { }
}

[GrainType("app.data-studio"), Screen("app.data-studio", Title = "Data Studio", Icon = "database", Category = "Data", Dock = 4)]
public sealed partial class DataStudioApp : WorkbenchScreenBase<DataStudioAppState>
{
    private readonly DataStudioEngine _localEngine = new();

    [ActivatorUtilitiesConstructor]
    public DataStudioApp([PersistentState("app-data-studio", "brain-state")] IPersistentState<DataStudioAppState> state)
        : base(state)
    {
    }

    internal DataStudioApp() : this(new InMemoryPersistentState<DataStudioAppState>()) { }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<DataStudioApp>(
        "data-studio",
        "1.0.0",
        description: "Zero-Docker SQL query workbench, CSV importer, and SQLite header inspector.",
        operations:
        [
            new("query", "Execute a read-only SQL query over seeded or imported tables."),
            new("import-csv", "Import a CSV table into Data Studio."),
        ]);

    public new DataStudioAppState State => base.State;

    public View Render() => PreviewView(State);

    [On]
    public async Task Query(DataStudioQuerySignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var engine = (IsAttached ? TryNeuron<IDataStudio>("default") : null) ?? _localEngine;
        var result = await engine.Query(signal.Sql);
        var status = result.Error ?? $"Returned {result.Rows.Length} row(s).";
        await Show(new DataStudioAppState(signal.Sql, result.Columns, result.Rows, status));
    }

    [On]
    public async Task ImportCsv(DataStudioImportCsvSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var engine = (IsAttached ? TryNeuron<IDataStudio>("default") : null) ?? _localEngine;
        await engine.ImportCsv(signal.TableName, signal.CsvContent);
        await Show(State with { Status = $"Imported CSV table '{signal.TableName}'." });
    }

    protected override Node RenderNode(DataStudioAppState state)
    {
        var table = new DataTable("Query Results", state.Columns, state.Rows, From: "Data Studio");
        var points = BuildChartPoints(state);
        return VStack(
            Space.Md,
            new Heading("Data Studio", 2, state.Status),
            new Text(state.Sql),
            table,
            new Chart("bar", "Series Preview", points, From: "Data Studio"));
    }

    private static ChartPointNode[] BuildChartPoints(DataStudioAppState state)
    {
        if (state.Columns.Length < 2 || state.Rows.Length == 0) { return []; }
        var points = new List<ChartPointNode>(state.Rows.Length);
        foreach (var row in state.Rows)
        {
            if (row.Length >= 2 && double.TryParse(row[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                points.Add(new ChartPointNode(row[0], value));
            }
        }
        return [.. points];
    }
}
