using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Data;

internal static class DataStudioDecisions
{
    public const string DefaultOwner = "app.data";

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
            Summary = $"Switched '{current.ChartTitle}' chart visualization to {normalizedKind.ToUpperInvariant()} ({current.Rows.Length} row(s), total €{current.Total:N0}).",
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

    public static string NormalizeSource(string raw) => NormalizeCsvPath(raw, "/work/q4-opportunities.csv");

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
}
