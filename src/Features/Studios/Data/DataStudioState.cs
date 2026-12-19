using System.Text.Json.Serialization;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Data;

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
