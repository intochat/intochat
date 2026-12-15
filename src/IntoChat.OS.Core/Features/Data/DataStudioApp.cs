/*
# Data Studio
Role: Default
Shipped: true
Operations: open, query, group-by, switch-chart, export-csv, to-markdraw

Interactive data analysis, SQL/CSV/JSON exploration, and chart visualization studio Neuron (apps/data).
Queries run through the data door (IData, ino/data) over workspace datasets (/work/*.csv, *.tsv, *.json); exports and
diagrams are written through IWorkspaceFiles, and synchronized with Ino chat and Markdraw Studio (apps/markdraw).
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Apps.Data;

[Signal("data.open")]
public sealed partial record DataStudioOpen(string? Source = null) : Signal;

[Signal("data.query")]
public sealed partial record DataStudioQuery(string? Query = null) : Signal;

[Signal("data.edit-query")]
public sealed partial record DataStudioEditQuery(string? Value = null) : Signal;

[Signal("data.execute-query")]
public sealed partial record DataStudioExecuteQuery(string? Query = null) : Signal;

[Signal("data.group-by")]
public sealed partial record DataStudioGroupBy(string? Column = null, string? Function = null) : Signal;

[Signal("data.switch-chart")]
public sealed partial record DataStudioSwitchChart(string? Kind = null) : Signal;

[Signal("data.export-csv")]
public sealed partial record DataStudioExportCsv(string? TargetPath = null) : Signal;

[Signal("data.to-markdraw")]
public sealed partial record DataStudioToMarkdraw(string? Document = null) : Signal;

public sealed partial record DataStudioAppState(
    string ActiveSource,
    string ActiveQuery,
    string ChartTitle,
    string ChartKind,
    string[] Columns,
    string[][] Rows,
    InoChartPoint[] ChartPoints,
    double Total,
    double Average,
    double Min,
    double Max,
    string Summary,
    string SourceNeuronUri,
    string[] WorkspaceDatasets,
    string? LastExportPath = null,
    string? LastMarkdrawPath = null)
{
    public DataStudioAppState() : this("", "", "", "bar", [], [], [], 0, 0, 0, 0, "No dataset loaded.", "neuron://local/apps/data", []) { }

    public string DraftQuery { get; init; } = "";
    public string? SelectedRowId { get; init; }

    [Invariant("ChartKind is bar, line, or pie."), JsonIgnore]
    public bool ValidChartKind => ChartKind is "bar" or "line" or "pie";

    [Invariant("Dataset collections are never null."), JsonIgnore]
    public bool CollectionsNonNull => Columns is not null && Rows is not null && ChartPoints is not null && WorkspaceDatasets is not null;

    public Rule HasDatasetRows() => Decision.Rule("dataset_empty", Rows, static r => r.Length == 0, "Load a dataset before exporting.");

    public Rule SupportedChartKind(string? kind) => Decision.Rule(
        "invalid_chart_kind",
        kind,
        static k => string.IsNullOrWhiteSpace(k) || k.Trim().ToLowerInvariant() is not ("bar" or "line" or "pie"),
        "Chart kind must be bar, line, or pie.");

    public Decision<DataStudioAppState> SwitchChart([Sample("bar", "line", "pie", "radar")] string kind) =>
        Decision.Check("switch-chart", SupportedChartKind(kind)) ?? Decision.Accept(DataStudioDecisions.DecideSwitchChart(this, kind));

    public Decision<DataStudioAppState> RecordCsvExport([Sample("/work/analytics-export.csv")] string targetPath) =>
        Decision.Check("export-csv", HasDatasetRows(), Decision.Rule("empty_export_path", targetPath, static p => string.IsNullOrWhiteSpace(p), "Target CSV path is required."))
        ?? Decision.Accept(DataStudioDecisions.DecideExportCsv(this, targetPath.Trim(), WorkspaceDatasets));

    public Decision<DataStudioAppState> RecordMarkdrawLineage([Sample("/work/data-lineage.markdraw")] string docPath) =>
        Decision.Check("to-markdraw", HasDatasetRows(), Decision.Rule("empty_markdraw_path", docPath, static p => string.IsNullOrWhiteSpace(p), "Target Markdraw path is required."))
        ?? Decision.Accept(DataStudioDecisions.DecideToMarkdraw(this, docPath.Trim()));
}

[Neuron("app.data"), Screen("app.data", Title = "Data Studio", Icon = "bar-chart-2", Category = "Studio")]
public sealed partial class DataStudioApp : AggregateScreen<DataStudioAppState>
{
    public const string DatasetComboKey = "dataset-selector";
    public const string ResultsTableKey = "results-table";

    private readonly ILogger _logger;

    public DataStudioApp() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public DataStudioApp(ILogger<DataStudioApp>? logger = null)
        => _logger = (ILogger?)logger ?? NullLogger<DataStudioApp>.Instance;

    private T? OptionalNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    // The data door: every query runs through it, and it reads the dataset from the brain's workspace.
    private IData? Data => OptionalNeuron<IData>(IData.DefaultKey);

    // The brain's workspace files: datasets are listed from it, exports and diagrams written to it.
    private IWorkspaceFiles? WorkspaceFiles => OptionalNeuron<IWorkspaceFiles>(WorkspaceFilesDefaults.Key);

    private DataStudioChildren ChildBuilders => new(
        Child<IComboBoxControl, ComboBoxProps>,
        Child<IQueryTableControl, QueryTableProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<IComboBoxControl, SelectionChanged>(DatasetComboKey);
        await FollowChild<IQueryTableControl, TableChanged>(ResultsTableKey);
        await FollowChild<IQueryTableControl, RowSelected>(ResultsTableKey);
    }

    public const string AppName = "data";

    public static AppBundle Bundle => AppBundle.FromScreen<DataStudioApp>(
        "data",
        "1.0.0",
        description: "Interactive data exploration, SQL/CSV/JSON relational analytics, KPI metrics, and live chart visualization synced with Ino and Markdraw.",
        operations:
        [
            new("open", "Open a CSV, TSV or JSON dataset by its workspace path."),
            new("query", "Run a SQL or natural-language analytical query (WHERE, GROUP BY, SUM/AVG/COUNT/MIN/MAX, ORDER BY, LIMIT)."),
            new("group-by", "Aggregate the active dataset by a column using SUM, AVG, COUNT, MIN, or MAX."),
            new("switch-chart", "Switch the active chart visualization between bar, line, and pie."),
            new("export-csv", "Export the current filtered or aggregated table as a CSV file in the workspace (/work/*.csv)."),
            new("to-markdraw", "Generate a live Markdraw data-lineage diagram from the active dataset and chart, saved in the workspace."),
        ],
        studio: true,
        toolbar:
        [
            new("open", Icon: "database", Label: "Open Dataset"),
            new("export-csv", Icon: "download", Label: "Export CSV"),
            new("to-markdraw", Icon: "pen-tool", Label: "Diagram in Markdraw"),
        ]);

    public new DataStudioAppState State => base.State;
    public View Render() => PreviewView(State);

    private string CurrentBrainId => ResolveBrainId()?.Value ?? string.Empty;

    [On]
    public Task Open(DataStudioOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var source = string.IsNullOrWhiteSpace(request.Source) ? State.ActiveSource : DataStudioDecisions.NormalizeSource(request.Source);
        return RunAndSetQueryResultAsync(source, DataStudioDecisions.BuildDefaultQueryForSource(source), State.ChartKind);
    }

    [On]
    public Task Query(DataStudioQuery request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var queryText = string.IsNullOrWhiteSpace(request.Query) ? State.ActiveQuery : request.Query.Trim();
        return RunAndSetQueryResultAsync(State.ActiveSource, queryText, State.ChartKind);
    }

    [On]
    public Task EditQuery(DataStudioEditQuery request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State with { DraftQuery = request.Value ?? "" });
    }

    [On]
    public Task ExecuteQuery(DataStudioExecuteQuery request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var queryText = !string.IsNullOrWhiteSpace(request.Query)
            ? request.Query.Trim()
            : !string.IsNullOrWhiteSpace(State.DraftQuery)
                ? State.DraftQuery.Trim()
                : !string.IsNullOrWhiteSpace(State.ActiveQuery)
                    ? State.ActiveQuery
                    : DataStudioDecisions.BuildDefaultQueryForSource(State.ActiveSource);
        return RunAndSetQueryResultAsync(State.ActiveSource, queryText, State.ChartKind);
    }

    [On]
    public Task GroupBy(DataStudioGroupBy request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sql = DataStudioDecisions.BuildGroupByQuery(State, request.Column, request.Function);
        return RunAndSetQueryResultAsync(State.ActiveSource, sql, State.ChartKind);
    }

    [On]
    public Task SwitchChart(DataStudioSwitchChart request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return string.IsNullOrWhiteSpace(request.Kind)
            ? Show(DataStudioDecisions.DecideSwitchChart(State, "bar"))
            : ApplyDecisionAsync(State.SwitchChart(DataStudioDecisions.NormalizeChartKind(request.Kind)));
    }

    [On]
    public async Task ExportCsv(DataStudioExportCsv request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // With no rows the export is refused by the same rule the button's guard shows.
        if (State.HasDatasetRows().Broken) { await ApplyDecisionAsync(State.RecordCsvExport("/work/analytics-export.csv")); return; }
        var stem = Path.GetFileNameWithoutExtension(State.ActiveSource);
        var targetPath = string.IsNullOrWhiteSpace(request.TargetPath) ? $"/work/{(string.IsNullOrWhiteSpace(stem) ? "analytics-export" : stem)}-export.csv" : DataStudioDecisions.NormalizeCsvExportPath(request.TargetPath);
        var failed = await WriteToWorkspaceAsync(targetPath, DataStudioDecisions.SerializeToCsv(State.Columns, State.Rows));
        var next = DataStudioDecisions.DecideExportCsv(State, targetPath, await ListWorkspaceDatasetsAsync(State.ActiveSource));
        await Show(failed is null ? next : next with { Summary = $"{next.Summary} It is kept in this screen only: {failed}" });
    }

    [On]
    public async Task ToMarkdraw(DataStudioToMarkdraw request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.HasDatasetRows().Broken) { await ApplyDecisionAsync(State.RecordMarkdrawLineage("/work/data-lineage.markdraw")); return; }
        var docPath = string.IsNullOrWhiteSpace(request.Document) ? "/work/data-lineage.markdraw" : DataStudioDecisions.NormalizeMarkdrawDocumentPath(request.Document);
        var summary = $"{State.Rows.Length} rows · Total {DataStudioDecisions.FormatMetric(State.Total)} · Avg {DataStudioDecisions.FormatMetric(State.Average)}";
        var failed = await WriteToWorkspaceAsync(docPath, DataStudioDecisions.BuildDataLineageMarkdraw(State.ChartTitle, State.Columns, summary, State.SourceNeuronUri));
        var next = DataStudioDecisions.DecideToMarkdraw(State, docPath);
        await Show(failed is null ? next : next with { Summary = $"{next.Summary} It is kept in this screen only: {failed}" });
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return SignalChild == DatasetComboKey && !string.IsNullOrWhiteSpace(changed.Id)
            ? Open(new DataStudioOpen(changed.Id))
            : Task.CompletedTask;
    }

    [On]
    public Task OnRowSelected(RowSelected selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        return SignalChild == ResultsTableKey
            ? Show(State with { SelectedRowId = selected.RowId })
            : Task.CompletedTask;
    }

    [On]
    public Task OnTableChanged(TableChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Task.CompletedTask;
    }

    protected override Node Render(DataStudioAppState state) => DataStudioViewRenderer.RenderNode(state, ChildBuilders);

    private async Task RunAndSetQueryResultAsync(string source, string queryText, string preferredChartKind)
    {
        var answer = await QueryAsync(DataStudioDecisions.QueryOver(source, queryText));
        var read = DataStudioDecisions.DatasetOf(answer) ?? source;
        await Show(DataStudioDecisions.DecideQueryResult(State, read, queryText, preferredChartKind, answer, await ListWorkspaceDatasetsAsync(read), CurrentBrainId));
    }

    // The data door's answer, or why there is none: no door bound, or the call refused.
    private async Task<InoToolResult> QueryAsync(string query)
    {
        if (Data is not { } data) { return new InoToolResult("This screen has no data door (ino/data).", Ok: false); }
        try
        {
            return await data.Query(query);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_querying_the_data_door(_logger, error);
            return new InoToolResult($"The data door refused the query: {error.Message}", Ok: false);
        }
    }

    // Writes the text as a workspace file; null when it is there, else why it is not.
    private async Task<string?> WriteToWorkspaceAsync(string path, string text)
    {
        if (WorkspaceFiles is not { } files) { return "this screen has no workspace."; }
        try
        {
            _ = await files.Write(path, System.Text.Encoding.UTF8.GetBytes(text));
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_writing_a_file_to_the_workspace(_logger, error);
            return error.Message;
        }
    }

    // The active source and the datasets at the top of the workspace.
    private async Task<string[]> ListWorkspaceDatasetsAsync(string activeSource)
    {
        var list = string.IsNullOrWhiteSpace(activeSource) ? new List<string>() : [activeSource];
        if (WorkspaceFiles is { } files)
        {
            try
            {
                list.AddRange((await files.List("")).Where(file => !file.IsFolder && Path.GetExtension(file.Name).ToLowerInvariant() is ".csv" or ".tsv" or ".json").Select(file => file.Path));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_listing_the_workspace_s_datasets(_logger, error);
            }
        }
        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "querying the data door")]
    private static partial void Warn_querying_the_data_door(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "writing a file to the workspace")]
    private static partial void Warn_writing_a_file_to_the_workspace(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "listing the workspace's datasets")]
    private static partial void Warn_listing_the_workspace_s_datasets(ILogger logger, Exception exception);
}
