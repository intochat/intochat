using DigitalBrain.UI;
using IntoChat.Features.Studios.Shared;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Data;

internal sealed record DataStudioChildren(
    Func<string, ComboBoxProps, Node> ComboBox,
    Func<string, QueryTableProps, Node> QueryTable);

internal static class DataStudioViewRenderer
{
    public const string AppOwner = "app.data";

    public static View Render(DataStudioAppState state) => new("Data Studio", RenderNode(state));

    public static Node RenderNode(DataStudioAppState state) => RenderNode(state, children: null);

    public static Node RenderNode(DataStudioAppState state, DataStudioChildren? children)
    {
        ArgumentNullException.ThrowIfNull(state);
        var hasRows = state.Rows.Length > 0;
        var hasQuery = !string.IsNullOrWhiteSpace(state.ActiveQuery);
        var isErrorState = !hasRows && hasQuery && !string.IsNullOrWhiteSpace(state.Summary) && state.Summary != "No dataset loaded.";
        var queryInputValue = string.IsNullOrEmpty(state.DraftQuery) ? state.ActiveQuery : state.DraftQuery;

        var toolbar = BuildToolbar(state, hasRows, isErrorState);
        var leadingPane = BuildLeadingPane(state, children, queryInputValue);
        var trailingPane = BuildTrailingPane(state, children, hasRows, isErrorState, queryInputValue);

        Node root = VStack(Space.Md)[
            toolbar,
            SplitPane(
                leadingPane,
                trailingPane,
                leadingExtent: 340,
                gap: Space.Lg,
                collapseBreakpoint: 720,
                sidebarCollapsible: true,
                minLeadingExtent: 260,
                maxLeadingExtent: 460,
                extentStorageKey: "data-studio-split")
        ];

        return BindOwner(root, AppOwner);
    }

    private static Node BuildToolbar(DataStudioAppState state, bool hasRows, bool isErrorState)
    {
        var actions = new List<Node>
        {
            StatusPill(
                isErrorState ? StatusKind.Error : (hasRows ? StatusKind.Done : StatusKind.Idle),
                isErrorState ? "Query refused" : (hasRows ? $"{state.Rows.Length} rows" : "No dataset")),
            Button("Export CSV", "download").Key("export-csv").Small().Sends(new DataStudioExportCsv()).Guard(state.HasDatasetRows()).ToNode(),
            PrimaryButton("Diagram in Markdraw", "pen-tool").Key("diagram-in-markdraw").Small().Sends(new DataStudioToMarkdraw("/work/data-lineage.markdraw")).Guard(state.HasDatasetRows()).ToNode(),
        };

        if (!string.IsNullOrWhiteSpace(state.LastMarkdrawPath))
        {
            actions.Add(GhostButton("Open in Markdraw", "external-link")
                .Key("open-markdraw")
                .Small()
                .WithIntent(IntentKind.OpenWindow, StudioWindowIntent.OpenApp("markdraw", state.LastMarkdrawPath).Arg)
                .ToNode());
        }

        return AdaptiveToolbar(
            string.IsNullOrWhiteSpace(state.ChartTitle) ? "Data Studio" : state.ChartTitle,
            subtitle: string.IsNullOrWhiteSpace(state.ActiveSource) ? "SQL · Cypher · CSV · JSON Analytics" : $"Source: {state.ActiveSource}",
            actions: actions,
            maxVisibleActions: 4,
            automationName: "Data Studio actions");
    }

    private static Node BuildLeadingPane(DataStudioAppState state, DataStudioChildren? children, string queryInputValue)
    {
        var distinctColumns = state.Columns.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
        List<Node?> queryControls =
        [
            children?.ComboBox(DataStudioApp.DatasetComboKey, DataStudioViewHelpers.BuildDatasetComboProps(state)),
            TextField("sql-query", "SELECT * FROM /work/dataset.csv").Key("query-input").Label("SQL / Cypher Query").Value(queryInputValue).SendsOnChange(new DataStudioEditQuery()),
            OverflowSafeActionRow(
                [
                    PrimaryButton("Run query", Icons.Play).Key("run-query").Small().Sends(new DataStudioExecuteQuery()).ToNode(),
                    Button("Bar", "bar-chart-2").Key("bar").Small().Style(OsMixStyles.FilterPill(string.Equals(state.ChartKind, "bar", StringComparison.OrdinalIgnoreCase))).Sends(new DataStudioSwitchChart("bar")).ToNode(),
                    Button("Line", "trending-up").Key("line").Small().Style(OsMixStyles.FilterPill(string.Equals(state.ChartKind, "line", StringComparison.OrdinalIgnoreCase))).Sends(new DataStudioSwitchChart("line")).ToNode(),
                    Button("Pie", "pie-chart").Key("pie").Small().Style(OsMixStyles.FilterPill(string.Equals(state.ChartKind, "pie", StringComparison.OrdinalIgnoreCase))).Sends(new DataStudioSwitchChart("pie")).ToNode(),
                    .. distinctColumns.Select(col => GhostButton($"Group by {col}", "layers").Key($"group-by-{col}").Small().Style(OsMixStyles.FilterPill(false)).Sends(new DataStudioGroupBy(col, "SUM")).ToNode()),
                ],
                maxVisible: 5,
                automationName: "Query and chart actions"),
        ];

        return VStack(
            Space.Md,
            Card("Query & Visualization", state.Summary).Style(OsMixStyles.Card())[VStack(Space.Sm, [.. queryControls])],
            CodeFeatureBlock("Query & Schema Inspection", DataStudioViewHelpers.BuildSchemaAndQueryInspection(state, queryInputValue), language: "sql", showLineNumbers: true, allowCopy: true, maxHeight: 240, automationName: "Query and schema inspection"));
    }

    private static Node BuildTrailingPane(DataStudioAppState state, DataStudioChildren? children, bool hasRows, bool isErrorState, string queryInputValue)
    {
        var sparkline = state.ChartPoints.Length > 1 ? state.ChartPoints.Select(static p => p.Value).ToArray() : null;
        var kpiGrid = Grid(4, Space.Sm)[
            MetricTile("kpi-data-total", "data", "Total", DataStudioDecisions.FormatMetric(state.Total), delta: hasRows ? $"{state.Rows.Length} rows" : "Idle", deltaTone: hasRows ? "accent" : "neutral", statusLabel: hasRows ? "Ready" : "Idle", statusTone: hasRows ? "done" : "neutral", sparkline: sparkline),
            MetricTile("kpi-data-avg", "data", "Average", DataStudioDecisions.FormatMetric(state.Average), delta: "Mean", deltaTone: "done", statusLabel: hasRows ? "Computed" : "Idle", statusTone: hasRows ? "done" : "neutral"),
            MetricTile("kpi-data-min", "data", "Minimum", DataStudioDecisions.FormatMetric(state.Min), delta: "Floor", deltaTone: "neutral"),
            MetricTile("kpi-data-max", "data", "Maximum", DataStudioDecisions.FormatMetric(state.Max), delta: "Peak", deltaTone: "neutral")
        ];

        Node? statusOrEmpty = isErrorState
            ? ErrorBoundaryCard("Could not execute query", state.Summary, detail: $"Source: {(string.IsNullOrWhiteSpace(state.ActiveSource) ? "(none)" : state.ActiveSource)}\nQuery: {queryInputValue}", retryLabel: "Retry query", retryCommand: Sends(new DataStudioExecuteQuery()))
            : (!hasRows ? Empty("No dataset loaded", "Choose a workspace CSV, TSV, or JSON file or enter a SQL/Cypher query to inspect schema, metrics, and charts.") : null);

        var chartNode = state.ChartPoints.Length > 0
            ? new Chart(state.ChartKind == "bar" ? "columns" : state.ChartKind, state.ChartTitle, [.. state.ChartPoints.Select(static p => new ChartPointNode(p.Label, p.Value))], SeriesName: "Current", SourceNeuronUri: state.SourceNeuronUri, From: state.ActiveSource, Prefix: "")
            : null;

        var tableNode = children is not null
            ? children.QueryTable(DataStudioApp.ResultsTableKey, DataStudioViewHelpers.BuildResultsTableProps(state))
            : Table($"{state.ChartTitle} ({state.Rows.Length} row(s))", state.Columns, state.Rows.Select(r => (IReadOnlyList<string>)r).ToArray(), sourceNeuronUri: state.SourceNeuronUri) with { From = state.ActiveSource };

        return VStack(Space.Md, kpiGrid, statusOrEmpty, chartNode, tableNode);
    }
}
