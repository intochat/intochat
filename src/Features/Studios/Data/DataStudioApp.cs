using System.Text;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Data;

[Neuron("app.data"), Screen("app.data", Title = "Data Studio", Icon = "bar-chart-2", Category = "Studio")]
public sealed partial class DataStudioApp : AggregateScreen<DataStudioAppState>
{
    public const string DatasetComboKey = "dataset-selector";
    public const string ResultsTableKey = "results-table";
    public const string AppName = "data";

    private readonly ILogger _logger;

    [ActivatorUtilitiesConstructor]
    public DataStudioApp(ILogger<DataStudioApp> logger) => _logger = logger;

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
    private IData? Data => OptionalNeuron<IData>(IData.DefaultKey);
    private IWorkspaceFiles? WorkspaceFiles => OptionalNeuron<IWorkspaceFiles>(WorkspaceFilesDefaults.Key);
    private DataStudioChildren ChildBuilders => new(Child<IComboBoxControl, ComboBoxProps>, Child<IQueryTableControl, QueryTableProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<IComboBoxControl, SelectionChanged>(DatasetComboKey);
        await FollowChild<IQueryTableControl, TableChanged>(ResultsTableKey);
        await FollowChild<IQueryTableControl, RowSelected>(ResultsTableKey);
    }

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
        return SignalChild == ResultsTableKey ? Show(State with { SelectedRowId = selected.RowId }) : Task.CompletedTask;
    }

    [On]
    public Task OnTableChanged(TableChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Task.CompletedTask;
    }

    protected override Node Render(DataStudioAppState state) => DataStudioViewRenderer.RenderNode(state, ChildBuilders);

    private T? OptionalNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    private async Task RunAndSetQueryResultAsync(string source, string queryText, string preferredChartKind)
    {
        var answer = await QueryAsync(DataStudioDecisions.QueryOver(source, queryText));
        var read = DataStudioDecisions.DatasetOf(answer) ?? source;
        await Show(DataStudioDecisions.DecideQueryResult(State, read, queryText, preferredChartKind, answer, await ListWorkspaceDatasetsAsync(read), CurrentBrainId));
    }

    private async Task<InoToolResult> QueryAsync(string query)
    {
        if (Data is not { } data) { return new InoToolResult("This screen has no data door (ino/data).", Ok: false); }
        try { return await data.Query(query); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnQueryingDataDoor(_logger, error);
            return new InoToolResult($"The data door refused the query: {error.Message}", Ok: false);
        }
    }

    private async Task<string?> WriteToWorkspaceAsync(string path, string text)
    {
        if (WorkspaceFiles is not { } files) { return "this screen has no workspace."; }
        try { _ = await files.Write(path, Encoding.UTF8.GetBytes(text)); return null; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnWritingWorkspaceFile(_logger, error);
            return error.Message;
        }
    }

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
                WarnListingDatasets(_logger, error);
            }
        }
        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Querying the data door failed.")]
    private static partial void WarnQueryingDataDoor(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Writing a file to the workspace failed.")]
    private static partial void WarnWritingWorkspaceFile(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Listing the workspace datasets failed.")]
    private static partial void WarnListingDatasets(ILogger logger, Exception exception);
}
