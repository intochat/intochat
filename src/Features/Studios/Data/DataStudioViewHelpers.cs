using System.Globalization;
using System.Text;
using DigitalBrain.UI;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Data;

internal static class DataStudioViewHelpers
{
    public static string BuildSchemaAndQueryInspection(DataStudioAppState state, string queryInputValue)
    {
        var sb = new StringBuilder();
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

    public static ComboBoxProps BuildDatasetComboProps(DataStudioAppState state)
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

        return new ComboBoxProps("Dataset", items, IsEnabled: items.Count > 0, AutomationName: "Workspace dataset selector", SelectedId: selected);
    }

    public static QueryTableProps BuildResultsTableProps(DataStudioAppState state)
    {
        var columns = BuildColumns(state.Columns);
        var rows = new QueryTableRow[state.Rows.Length];
        for (var i = 0; i < state.Rows.Length; i++)
        {
            rows[i] = new QueryTableRow($"row-{i.ToString(CultureInfo.InvariantCulture)}", state.Rows[i]);
        }

        var selected = state.SelectedRowId is { } sel && rows.Any(r => string.Equals(r.Id, sel, StringComparison.Ordinal)) ? sel : null;
        var title = string.IsNullOrWhiteSpace(state.ChartTitle)
            ? $"Results ({state.Rows.Length} row(s))"
            : $"{state.ChartTitle} ({state.Rows.Length} row(s))";

        return new QueryTableProps(title, columns, IsEnabled: true, AutomationName: title, Rows: rows, SelectedRowId: selected);
    }

    private static List<QueryTableColumn> BuildColumns(string[] rawColumns)
    {
        var columns = new List<QueryTableColumn>(Math.Max(1, rawColumns.Length));
        if (rawColumns.Length == 0)
        {
            columns.Add(new QueryTableColumn("result", "Result"));
            return columns;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < rawColumns.Length; i++)
        {
            var raw = string.IsNullOrWhiteSpace(rawColumns[i]) ? $"col_{i.ToString(CultureInfo.InvariantCulture)}" : rawColumns[i];
            var id = seen.Add(raw) ? raw : $"{raw}_{i.ToString(CultureInfo.InvariantCulture)}";
            seen.Add(id);
            columns.Add(new QueryTableColumn(id, raw));
        }
        return columns;
    }

    private static string FormatDatasetLabel(string path)
    {
        var file = Path.GetFileName(path);
        return string.IsNullOrWhiteSpace(file) ? path : $"{file} ({path})";
    }
}
