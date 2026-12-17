using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Data;

internal sealed record DataStudioChildren(
    Func<string, ComboBoxProps, Node> ComboBox,
    Func<string, QueryTableProps, Node> QueryTable);

internal static class DataStudioViewRenderer
{
    public const string AppOwner = "app.data";

    public static Node RenderNode(DataStudioAppState state) => RenderNode(state, children: null);

    public static Node RenderNode(DataStudioAppState state, DataStudioChildren? children)
    {
        ArgumentNullException.ThrowIfNull(state);
        var hasRows = state.Rows.Length > 0;
        var hasQuery = !string.IsNullOrWhiteSpace(state.ActiveQuery);
        var isErrorState = !hasRows && hasQuery && !string.IsNullOrWhiteSpace(state.Summary) && state.Summary != "No dataset loaded.";
        var distinctColumns = state.Columns.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
        var queryInputValue = string.IsNullOrEmpty(state.DraftQuery) ? state.ActiveQuery : state.DraftQuery;

        var sparkline = state.ChartPoints.Length > 1
            ? state.ChartPoints.Select(static p => p.Value).ToArray()
            : null;

        var queryControls = new List<Node?>
        {
            children?.ComboBox(DataStudioApp.DatasetComboKey, BuildDatasetComboProps(state)),
            TextField("sql-query", "SELECT * FROM /work/dataset.csv")
                .Key("query-input")
                .Label("SQL / Cypher Query")
                .Value(queryInputValue)
                .SendsOnChange(new DataStudioEditQuery()),
            OverflowSafeActionRow(
                [
                    PrimaryButton("Run query", Icons.Play)
                        .Key("run-query")
                        .Small()
                        .Sends(new DataStudioExecuteQuery())
                        .ToNode(),
                    Button("Bar", "bar-chart-2").Key("bar").Small().Style(OsMixStyles.FilterPill(string.Equals(state.ChartKind, "bar", StringComparison.OrdinalIgnoreCase))).Sends(new DataStudioSwitchChart("bar")).ToNode(),
                    Button("Line", "trending-up").Key("line").Small().Style(OsMixStyles.FilterPill(string.Equals(state.ChartKind, "line", StringComparison.OrdinalIgnoreCase))).Sends(new DataStudioSwitchChart("line")).ToNode(),
                    Button("Pie", "pie-chart").Key("pie").Small().Style(OsMixStyles.FilterPill(string.Equals(state.ChartKind, "pie", StringComparison.OrdinalIgnoreCase))).Sends(new DataStudioSwitchChart("pie")).ToNode(),
                    .. distinctColumns.Select(col =>
                        GhostButton($"Group by {col}", "layers")
                            .Key($"group-by-{col}")
                            .Small()
                            .Style(OsMixStyles.FilterPill(false))
                            .Sends(new DataStudioGroupBy(col, "SUM"))
                            .ToNode()),
                ],
                maxVisible: 5,
                automationName: "Query and chart actions"),
        };

        var headerActions = new List<Node>
        {
            StatusPill(
                isErrorState ? StatusKind.Error : (hasRows ? StatusKind.Done : StatusKind.Idle),
                isErrorState ? "Query refused" : (hasRows ? $"{state.Rows.Length} rows" : "No dataset")),
            Button("Export CSV", "download")
                .Key("export-csv")
                .Small()
                .Sends(new DataStudioExportCsv())
                .Guard(state.HasDatasetRows())
                .ToNode(),
            PrimaryButton("Diagram in Markdraw", "pen-tool")
                .Key("diagram-in-markdraw")
                .Small()
                .Sends(new DataStudioToMarkdraw("/work/data-lineage.markdraw"))
                .Guard(state.HasDatasetRows())
                .ToNode(),
        };

        if (!string.IsNullOrWhiteSpace(state.LastMarkdrawPath))
        {
            headerActions.Add(
                GhostButton("Open in Markdraw", "external-link")
                    .Key("open-markdraw")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("markdraw", state.LastMarkdrawPath).Arg)
                    .ToNode());
        }

        var toolbar = AdaptiveToolbar(
            string.IsNullOrWhiteSpace(state.ChartTitle) ? "Data Studio" : state.ChartTitle,
            subtitle: string.IsNullOrWhiteSpace(state.ActiveSource) ? "SQL · Cypher · CSV · JSON Analytics" : $"Source: {state.ActiveSource}",
            actions: headerActions,
            maxVisibleActions: 4,
            automationName: "Data Studio actions");

        var schemaPreview = BuildSchemaAndQueryInspection(state, queryInputValue);

        var leadingPane = VStack(
            Space.Md,
            Card("Query & Visualization", state.Summary)
                .Style(OsMixStyles.Card())[
                VStack(Space.Sm, [.. queryControls])
            ],
            CodeFeatureBlock(
                "Query & Schema Inspection",
                schemaPreview,
                language: "sql",
                showLineNumbers: true,
                allowCopy: true,
                maxHeight: 240,
                automationName: "Query and schema inspection"));

        var tableNode = children is not null
            ? children.QueryTable(DataStudioApp.ResultsTableKey, BuildResultsTableProps(state))
            : Table(
                $"{state.ChartTitle} ({state.Rows.Length} row(s))",
                state.Columns,
                state.Rows.Select(r => (IReadOnlyList<string>)r).ToArray(),
                sourceNeuronUri: state.SourceNeuronUri) with
            {
                From = state.ActiveSource,
            };

        var kpiGrid = Grid(4, Space.Sm)[
            MetricTile("kpi-data-total", "data", "Total", DataStudioDecisions.FormatMetric(state.Total), delta: hasRows ? $"{state.Rows.Length} rows" : "Idle", deltaTone: hasRows ? "accent" : "neutral", statusLabel: hasRows ? "Ready" : "Idle", statusTone: hasRows ? "done" : "neutral", sparkline: sparkline),
            MetricTile("kpi-data-avg", "data", "Average", DataStudioDecisions.FormatMetric(state.Average), delta: "Mean", deltaTone: "done", statusLabel: hasRows ? "Computed" : "Idle", statusTone: hasRows ? "done" : "neutral"),
            MetricTile("kpi-data-min", "data", "Minimum", DataStudioDecisions.FormatMetric(state.Min), delta: "Floor", deltaTone: "neutral"),
            MetricTile("kpi-data-max", "data", "Maximum", DataStudioDecisions.FormatMetric(state.Max), delta: "Peak", deltaTone: "neutral")
        ];

        Node? statusOrEmpty = isErrorState
            ? ErrorBoundaryCard(
                "Could not execute query",
                state.Summary,
                detail: $"Source: {(string.IsNullOrWhiteSpace(state.ActiveSource) ? "(none)" : state.ActiveSource)}\nQuery: {queryInputValue}",
                retryLabel: "Retry query",
                retryCommand: Sends(new DataStudioExecuteQuery()))
            : (!hasRows
                ? Empty(
                    "No dataset loaded",
                    "Choose a workspace CSV, TSV, or JSON file or enter a SQL/Cypher query to inspect schema, metrics, and charts.")
                : null);

        var trailingPane = VStack(
            Space.Md,
            kpiGrid,
            statusOrEmpty,
            state.ChartPoints.Length > 0
                ? new Chart(
                    state.ChartKind == "bar" ? "columns" : state.ChartKind,
                    state.ChartTitle,
                    [.. state.ChartPoints.Select(static point => new ChartPointNode(point.Label, point.Value))],
                    SeriesName: "Current",
                    SourceNeuronUri: state.SourceNeuronUri,
                    From: state.ActiveSource,
                    Prefix: "")
                : null,
            tableNode);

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

    private static string BuildSchemaAndQueryInspection(DataStudioAppState state, string queryInputValue)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.IsNullOrWhiteSpace(queryInputValue)
            ? "-- Enter a SQL or Cypher query to inspect /work/*.csv, *.tsv, or *.json"
            : queryInputValue.Trim());
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"-- Source: {(string.IsNullOrWhiteSpace(state.ActiveSource) ? "(unselected)" : state.ActiveSource)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"-- Datasets: {state.WorkspaceDatasets.Length} · Columns: {state.Columns.Length} · Rows: {state.Rows.Length}");
        if (state.Columns.Length > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"-- Schema: {string.Join(", ", state.Columns)}");
        }

        return sb.ToString().TrimEnd();
    }

    private static ComboBoxProps BuildDatasetComboProps(DataStudioAppState state)
    {
        var items = new List<ComboBoxOption>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(state.ActiveSource) && seen.Add(state.ActiveSource))
        {
            items.Add(new ComboBoxOption(state.ActiveSource, FormatDatasetLabel(state.ActiveSource)));
        }

        foreach (var path in state.WorkspaceDatasets ?? [])
        {
            if (!string.IsNullOrWhiteSpace(path) && seen.Add(path))
            {
                items.Add(new ComboBoxOption(path, FormatDatasetLabel(path)));
            }
        }

        var selected = !string.IsNullOrWhiteSpace(state.ActiveSource) && items.Any(o => string.Equals(o.Id, state.ActiveSource, StringComparison.Ordinal))
            ? state.ActiveSource
            : null;

        return new ComboBoxProps(
            "Dataset",
            items,
            IsEnabled: items.Count > 0,
            AutomationName: "Workspace dataset selector",
            SelectedId: selected);
    }

    private static string FormatDatasetLabel(string path)
    {
        var file = Path.GetFileName(path);
        return string.IsNullOrWhiteSpace(file) ? path : $"{file} ({path})";
    }

    private static QueryTableProps BuildResultsTableProps(DataStudioAppState state)
    {
        var columns = new List<QueryTableColumn>(Math.Max(1, state.Columns.Length));
        var seenCols = new HashSet<string>(StringComparer.Ordinal);
        if (state.Columns.Length == 0)
        {
            columns.Add(new QueryTableColumn("result", "Result"));
        }
        else
        {
            for (var i = 0; i < state.Columns.Length; i++)
            {
                var raw = string.IsNullOrWhiteSpace(state.Columns[i]) ? $"col_{i.ToString(CultureInfo.InvariantCulture)}" : state.Columns[i];
                var id = raw;
                if (!seenCols.Add(id))
                {
                    id = $"{raw}_{i.ToString(CultureInfo.InvariantCulture)}";
                    seenCols.Add(id);
                }

                columns.Add(new QueryTableColumn(id, raw));
            }
        }

        var rows = new QueryTableRow[state.Rows.Length];
        for (var i = 0; i < state.Rows.Length; i++)
        {
            rows[i] = new QueryTableRow($"row-{i.ToString(CultureInfo.InvariantCulture)}", state.Rows[i]);
        }

        var selected = state.SelectedRowId is { } sel && rows.Any(r => string.Equals(r.Id, sel, StringComparison.Ordinal))
            ? sel
            : null;

        var title = string.IsNullOrWhiteSpace(state.ChartTitle)
            ? $"Results ({state.Rows.Length} row(s))"
            : $"{state.ChartTitle} ({state.Rows.Length} row(s))";

        return new QueryTableProps(
            title,
            columns,
            IsEnabled: true,
            AutomationName: title,
            Rows: rows,
            SelectedRowId: selected);
    }

    public static View Render(DataStudioAppState state) => new("Data Studio", RenderNode(state));
}
