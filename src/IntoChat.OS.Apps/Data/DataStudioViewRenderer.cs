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
        var distinctColumns = state.Columns.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
        var queryInputValue = string.IsNullOrEmpty(state.DraftQuery) ? state.ActiveQuery : state.DraftQuery;

        var queryControls = new List<Node?>
        {
            children?.ComboBox(DataStudioApp.DatasetComboKey, BuildDatasetComboProps(state)),
            TextField("sql-query", "SELECT * FROM /work/dataset.csv")
                .Key("query-input")
                .Label("SQL Query")
                .Value(queryInputValue)
                .SendsOnChange(new DataStudioEditQuery()),
            HStack(Space.Sm,
            [
                PrimaryButton("Run query", Icons.Play)
                    .Key("run-query")
                    .Small()
                    .Sends(new DataStudioExecuteQuery()),
                Button("Bar", "bar-chart-2").Key("bar").Small().Style(OsMixStyles.FilterPill(string.Equals(state.ChartKind, "bar", StringComparison.OrdinalIgnoreCase))).Sends(new DataStudioSwitchChart("bar")),
                Button("Line", "trending-up").Key("line").Small().Style(OsMixStyles.FilterPill(string.Equals(state.ChartKind, "line", StringComparison.OrdinalIgnoreCase))).Sends(new DataStudioSwitchChart("line")),
                Button("Pie", "pie-chart").Key("pie").Small().Style(OsMixStyles.FilterPill(string.Equals(state.ChartKind, "pie", StringComparison.OrdinalIgnoreCase))).Sends(new DataStudioSwitchChart("pie")),
                .. distinctColumns.Select(col =>
                    GhostButton($"Group by {col}", "layers")
                        .Key($"group-by-{col}")
                        .Small()
                        .Style(OsMixStyles.FilterPill(false))
                        .Sends(new DataStudioGroupBy(col, "SUM"))
                        .ToNode()),
            ]),
        };

        var headerActions = new List<Node?>
        {
            StatusPill(hasRows ? StatusKind.Done : StatusKind.Idle, hasRows ? $"{state.Rows.Length} rows" : "No dataset"),
            Button("Export CSV", "download")
                .Key("export-csv")
                .Small()
                .Sends(new DataStudioExportCsv())
                .Guard(state.HasDatasetRows()),
            PrimaryButton("Diagram in Markdraw", "pen-tool")
                .Key("diagram-in-markdraw")
                .Small()
                .Sends(new DataStudioToMarkdraw("/work/data-lineage.markdraw"))
                .Guard(state.HasDatasetRows()),
            !string.IsNullOrWhiteSpace(state.LastMarkdrawPath)
                ? GhostButton("Open in Markdraw", "external-link")
                    .Key("open-markdraw")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("markdraw", state.LastMarkdrawPath).Arg)
                    .ToNode()
                : null,
        };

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

        Node root = VStack(Space.Md)[
            HeaderBar(
                string.IsNullOrWhiteSpace(state.ChartTitle) ? "Data Studio" : state.ChartTitle,
                string.IsNullOrWhiteSpace(state.ActiveSource) ? "SQL · CSV · JSON Analytics" : $"Source: {state.ActiveSource}",
                [.. headerActions]),
            Grid(4, Space.Sm)[
                StatCard("kpi-data-total", "Total", DataStudioDecisions.FormatMetric(state.Total), hasRows ? $"{state.Rows.Length} rows" : "Idle", BadgeTone.Accent, "bar-chart-2"),
                StatCard("kpi-data-avg", "Average", DataStudioDecisions.FormatMetric(state.Average), "Mean", BadgeTone.Done, "trending-up"),
                StatCard("kpi-data-min", "Minimum", DataStudioDecisions.FormatMetric(state.Min), "Floor", BadgeTone.Neutral, "arrow-down"),
                StatCard("kpi-data-max", "Maximum", DataStudioDecisions.FormatMetric(state.Max), "Peak", BadgeTone.Neutral, "arrow-up")
            ],
            Card("Query & Visualization", state.Summary)
                .Style(OsMixStyles.Card())[
                VStack(Space.Sm, [.. queryControls])
            ],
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
            tableNode
        ];

        return BindOwner(root, AppOwner);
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
