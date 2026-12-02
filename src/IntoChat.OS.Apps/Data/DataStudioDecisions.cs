using System.Globalization;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Data;

internal static class DataStudioDecisions
{
    public const string DefaultOwner = "app.data";

    public static string FormatMetric(double value)
        => Math.Abs(value % 1) < 0.005
            ? value.ToString("N0", CultureInfo.InvariantCulture)
            : value.ToString("N2", CultureInfo.InvariantCulture);

    public static DataStudioAppState DecideQueryResult(
        DataStudioAppState current,
        string source,
        string queryText,
        string preferredChartKind,
        InoToolResult answer,
        string[] datasets,
        string brainId)
    {
        ArgumentNullException.ThrowIfNull(answer);
        // A refusal, or a query that matched no dataset, clears the table and says why.
        var table = answer.Ok && answer.Card is { } card ? card : new InoCard("", "table", "", answer.Text, "", "refused");
        var points = table.ChartPoints ?? [];
        return current with
        {
            ActiveSource = source,
            ActiveQuery = queryText,
            DraftQuery = queryText,
            SelectedRowId = null,
            ChartTitle = table.Title,
            ChartKind = NormalizeChartKind(string.IsNullOrWhiteSpace(preferredChartKind) ? table.ChartKind : preferredChartKind),
            Columns = table.Columns ?? [],
            Rows = table.Rows ?? [],
            ChartPoints = points,
            Total = Math.Round(points.Sum(p => p.Value), 2),
            Average = points.Length > 0 ? Math.Round(points.Average(p => p.Value), 2) : 0,
            Min = points.Length > 0 ? Math.Round(points.Min(p => p.Value), 2) : 0,
            Max = points.Length > 0 ? Math.Round(points.Max(p => p.Value), 2) : 0,
            Summary = table.Summary,
            SourceNeuronUri = string.IsNullOrWhiteSpace(table.SourceNeuronUri) ? $"neuron://{brainId}/apps/data" : table.SourceNeuronUri,
            WorkspaceDatasets = datasets,
        };
    }

    public static string BuildGroupByQuery(DataStudioAppState state, string? requestedColumn, string? requestedFunction)
    {
        ArgumentNullException.ThrowIfNull(state);
        var columns = state.Columns ?? [];
        var groupCol = !string.IsNullOrWhiteSpace(requestedColumn)
            ? requestedColumn.Trim()
            : columns.FirstOrDefault(static c => !string.IsNullOrWhiteSpace(c)) ?? "Category";
        var fn = string.IsNullOrWhiteSpace(requestedFunction) ? "SUM" : requestedFunction.Trim().ToUpperInvariant();
        if (fn is not ("SUM" or "AVG" or "COUNT" or "MIN" or "MAX"))
        {
            fn = "SUM";
        }

        var valueCol = FindNumericValueColumn(columns, state.Rows ?? [], groupCol);
        var aggregate = fn == "COUNT" || valueCol is null ? "COUNT(*)" : $"{fn}({valueCol})";
        return string.IsNullOrWhiteSpace(state.ActiveSource)
            ? $"SELECT {groupCol}, {aggregate} GROUP BY {groupCol}"
            : $"SELECT {groupCol}, {aggregate} FROM {state.ActiveSource} GROUP BY {groupCol}";
    }

    private static string? FindNumericValueColumn(string[] columns, string[][] rows, string excludeColumn)
    {
        for (var c = 0; c < columns.Length; c++)
        {
            var name = columns[c];
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name, excludeColumn, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var hasNumeric = false;
            var allValid = true;
            foreach (var row in rows)
            {
                if (c >= row.Length) { continue; }
                var cell = row[c]?.Trim();
                if (string.IsNullOrEmpty(cell)) { continue; }
                if (double.TryParse(cell, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out _))
                {
                    hasNumeric = true;
                }
                else
                {
                    allValid = false;
                    break;
                }
            }

            if (hasNumeric && allValid)
            {
                return name;
            }
        }

        return columns.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && !string.Equals(c, excludeColumn, StringComparison.OrdinalIgnoreCase));
    }

    // The query as sent to the data door: one that names no dataset runs over the active one.
    public static string QueryOver(string source, string queryText)
        => string.IsNullOrWhiteSpace(source)
            || queryText.Contains(source, StringComparison.OrdinalIgnoreCase)
            || System.Text.RegularExpressions.Regex.IsMatch(queryText, @"\bFROM\s|\.(csv|tsv|json)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            ? queryText
            : $"{queryText} FROM {source}";

    // The workspace dataset the answer was read from, from its source (neuron://{brain}/files/work/x.csv#dataset).
    public static string? DatasetOf(InoToolResult answer)
    {
        const string files = "/files/", tag = "#dataset";
        if (answer?.Card?.SourceNeuronUri is not { } uri || !uri.EndsWith(tag, StringComparison.Ordinal)) { return null; }
        var start = uri.IndexOf(files, StringComparison.Ordinal);
        return start < 0 ? null : uri[(start + files.Length - 1)..^tag.Length];
    }

    public static string SerializeToCsv(IReadOnlyList<string> columns, IReadOnlyList<string[]> rows)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join(",", columns.Select(EscapeCsvCell)));
        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(",", row.Select(EscapeCsvCell)));
        }
        return sb.ToString().TrimEnd();
    }

    private static string EscapeCsvCell(string value)
        => value.Contains(',', StringComparison.Ordinal) || value.Contains('"', StringComparison.Ordinal)
            ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : value;

    public static DataStudioAppState DecideSwitchChart(DataStudioAppState current, string? kind)
    {
        var normalizedKind = NormalizeChartKind(kind);
        return current with
        {
            ChartKind = normalizedKind,
            Summary = $"Switched '{current.ChartTitle}' chart visualization to {normalizedKind.ToUpperInvariant()} ({current.Rows.Length} row(s), total {FormatMetric(current.Total)}).",
        };
    }

    public static DataStudioAppState DecideExportCsv(DataStudioAppState current, string targetPath, string[] datasets) =>
        current with
        {
            LastExportPath = targetPath,
            WorkspaceDatasets = datasets,
            Summary = $"Exported {current.Rows.Length} row(s) from '{current.ChartTitle}' to {targetPath}.",
        };

    public static DataStudioAppState DecideToMarkdraw(DataStudioAppState current, string docPath) =>
        current with
        {
            LastMarkdrawPath = docPath,
            Summary = $"Generated Markdraw data-lineage diagram for '{current.ChartTitle}' at {docPath}.",
        };

    public static string NormalizeChartKind(string? kind) => (kind ?? "bar").Trim().ToLowerInvariant() switch
    {
        "pie" => "pie",
        "line" => "line",
        _ => "bar",
    };

    public static string NormalizeSource(string raw) => NormalizeCsvPath(raw, "/work/dataset.csv");

    public static string NormalizeCsvExportPath(string raw) => NormalizeCsvPath(raw, "/work/analytics-export.csv");

    public static string NormalizeCsvPath(string raw, string fallback) => StoredPath(raw, fallback, ".csv");

    // A workspace path, kept with its folders ("reports/q4.csv"), in the stored form "/work/..."; the fallback when the
    // text is not a safe relative path.
    internal static string StoredPath(string? raw, string fallback, string extension)
    {
        var text = (raw ?? string.Empty).Trim().Trim('"', '\'', '`').Replace('\\', '/');
        if (text.StartsWith("/work/", StringComparison.OrdinalIgnoreCase)) { text = text["/work/".Length..]; }
        if (!IntoChat.OS.Host.Primitives.SafeRelativePath.TryParse(text.TrimStart('/'), out var safe) || safe.Value.Length == 0) { return fallback; }
        var clean = safe.Value;
        if (!Path.HasExtension(clean)) { clean += extension; }
        return $"/work/{clean}";
    }

    public static string BuildDefaultQueryForSource(string source) => $"SELECT * FROM {source}";

    public static string NormalizeMarkdrawDocumentPath(string? raw)
        => StoredPath(raw, "/work/data-lineage.markdraw", ".markdraw");

    public static string BuildDataLineageMarkdraw(string title, IReadOnlyList<string> columns, string rowsSummary, string sourceUri)
    {
        var safeTitle = string.IsNullOrWhiteSpace(title) ? "Dataset Analysis Flow" : title.Trim();
        var colList = columns.Count > 0 ? string.Join(", ", columns.Take(5)) : "Columns";

        return $$"""
            # {{safeTitle}} — Data Lineage & Visual Schema

            Generated by **Data Studio** from `{{sourceUri}}` ({{rowsSummary}}).

            ```markdraw
            @background #0f172a
            @grid 20

            frame "{{safeTitle}} · Data Flow" id=data-frame at 40,40 size 880x400
            rect "Source: {{sourceUri}}" id=source-node at 80,110 size 250x80 fill=#1e3a8a color=#60a5fa rounded=10
            rect "Schema ({{colList}})" id=schema-node at 390,110 size 240x80 fill=#064e3b color=#34d399 rounded=10
            diamond "Aggregation & Filter" id=agg-node at 690,105 size 200x90 fill=#422006 color=#f59e0b
            rect "{{rowsSummary}}" id=summary-node at 220,275 size 280x80 fill=#1e1b4b color=#818cf8 rounded=10
            rect "Interactive Chart & CSV Export" id=chart-output at 560,275 size 260x80 fill=#3b0764 color=#c084fc rounded=10

            arrow source-node -> schema-node "Load Columns" color=#60a5fa
            arrow schema-node -> agg-node "Query & Group" color=#34d399
            arrow agg-node -> summary-node "Metrics" color=#818cf8
            arrow agg-node -> chart-output "Render UI" color=#c084fc
            ```
            """;
    }
}
