using System.Text;
using System.Text.Json;

namespace IntoChat.OS.Modules.Apps;

internal static class DataAnalyticsEngine
{
    internal sealed record DatasetRecord(string[] Columns, List<string[]> Rows, string Title, string CurrencyPrefix, string EntityLabel);

    internal static async Task<DataQueryResult> ExecuteOnWorkspaceAsync(
        string queryOrPrompt,
        string database,
        BrainWorkspaceFiles? workspace,
        DigitalBrain.BrainId brain = default)
    {
        if (workspace is not null && DataQueryParser.TryExtractDatasetFileToken(queryOrPrompt) is { } fileToken)
        {
            var located = await workspace.Located(fileToken)
                ?? (!Path.HasExtension(fileToken) ? await workspace.Located(fileToken + ".csv") : null);
            if (located is not null && await workspace.Read(located) is { Length: > 0 } bytes)
            {
                return Execute(queryOrPrompt, database, (located, Encoding.UTF8.GetString(bytes)), brain);
            }
        }

        return Execute(queryOrPrompt, database, dataset: null, brain);
    }

    internal static DataQueryResult Execute(
        string queryOrPrompt,
        string database,
        (string Path, string Text)? dataset,
        DigitalBrain.BrainId brain = default)
    {
        var chartKind = DataQueryParser.InferChartKind(queryOrPrompt);
        DigitalBrain.BrainId? resolvedBrain = string.IsNullOrEmpty(brain.Value) ? null : brain;

        if (dataset is { } file && !string.IsNullOrWhiteSpace(file.Text))
        {
            var parsedDataset = ParseFileDataset(file.Path, file.Text);
            if (parsedDataset.Rows.Count > 0)
            {
                return DataAnalyticsPipeline.Run(parsedDataset, queryOrPrompt, chartKind, file.Path, BuildDatasetUri(resolvedBrain, file.Path));
            }
        }

        if (!queryOrPrompt.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase)
            && TryParseInlinePromptDataset(queryOrPrompt) is { } inlineDataset)
        {
            return DataAnalyticsPipeline.Run(inlineDataset, queryOrPrompt, chartKind, "inline prompt data", BuildInlineChartUri(resolvedBrain));
        }

        return CreateEmptyResult(resolvedBrain, database, chartKind);
    }

    private static DataQueryResult CreateEmptyResult(DigitalBrain.BrainId? brain, string database, string chartKind) => new(
        ChartTitle: $"No Data ({database})",
        Columns: [],
        Rows: [],
        ChartKind: chartKind,
        ChartPoints: [],
        Summary: $"No dataset found matching query or file reference in database '{database}'.",
        SourceUri: brain is { } scoped ? $"neuron://{scoped.Value}/data/{database}/empty" : $"neuron:///data/{database}/empty",
        TotalValue: 0.0,
        AverageValue: 0.0,
        MinValue: 0.0,
        MaxValue: 0.0);

    private static string BuildDatasetUri(DigitalBrain.BrainId? brain, string vfsPath)
        => brain is { } scoped ? $"neuron://{scoped.Value}/files{vfsPath}#dataset" : $"neuron:///files{vfsPath}#dataset";

    private static string BuildInlineChartUri(DigitalBrain.BrainId? brain)
        => brain is { } scoped ? $"neuron://{Host.Primitives.AppRef.Of(scoped, "ino").Key}/chart#inline" : "neuron:///apps/ino/chart#inline";

    private static DatasetRecord? TryParseInlinePromptDataset(string prompt)
    {
        var matches = DataQueryParser.InlineKeyValueRegex().Matches(prompt);
        if (matches.Count < 2) { return null; }

        var rows = matches
            .Select(m => new[] { m.Groups["label"].Value.Trim(), m.Groups["val"].Value.Trim() })
            .Where(r => !string.IsNullOrWhiteSpace(r[0]))
            .ToList();
        return rows.Count >= 2 ? new DatasetRecord(["Category", "Value"], rows, "Custom Inline Chart", DetectCurrencyPrefix(rows), "data point(s)") : null;
    }

    private static DatasetRecord ParseFileDataset(string vfsPath, string rawText)
    {
        var title = $"{Path.GetFileNameWithoutExtension(Path.GetFileName(vfsPath))} Analytics";
        var trimmed = rawText.Trim();
        if (vfsPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith('[')) { return ParseJsonDataset(title, trimmed); }

        var separator = vfsPath.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase) || trimmed.Contains('\t', StringComparison.Ordinal) ? '\t' : ',';
        var lines = trimmed.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) { return new DatasetRecord([], [], title, string.Empty, "row(s)"); }

        var headers = DataQueryParser.SplitDelimitedLine(lines[0], separator);
        var rows = BuildDelimitedRows(lines, headers.Length, separator);
        return new DatasetRecord(headers, rows, title, DetectCurrencyPrefix(rows), "row(s)");
    }

    private static List<string[]> BuildDelimitedRows(string[] lines, int headerCount, char separator)
    {
        var rows = new List<string[]>();
        for (var i = 1; i < lines.Length; i++)
        {
            var cells = DataQueryParser.SplitDelimitedLine(lines[i], separator);
            if (cells.Length == 0) { continue; }
            if (cells.Length < headerCount)
            {
                Array.Resize(ref cells, headerCount);
                for (var c = 0; c < cells.Length; c++) { cells[c] ??= string.Empty; }
            }
            rows.Add(cells);
        }
        return rows;
    }

    private static DatasetRecord ParseJsonDataset(string title, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("rows", out var rowsProp)) { root = rowsProp; }
            if (root.ValueKind != JsonValueKind.Array) { return new DatasetRecord([], [], title, string.Empty, "row(s)"); }

            var columns = new List<string>();
            var objects = root.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).ToArray();
            foreach (var prop in objects.SelectMany(item => item.EnumerateObject()))
            {
                if (!columns.Contains(prop.Name, StringComparer.OrdinalIgnoreCase)) { columns.Add(prop.Name); }
            }
            var rows = objects.Select(item => columns.Select(col =>
                item.TryGetProperty(col, out var val) ? (val.ValueKind == JsonValueKind.String ? val.GetString() ?? string.Empty : val.GetRawText()) : string.Empty).ToArray()).ToList();
            return new DatasetRecord([.. columns], rows, title, DetectCurrencyPrefix(rows), "row(s)");
        }
        catch (JsonException) { return new DatasetRecord([], [], title, string.Empty, "row(s)"); }
    }

    private static string DetectCurrencyPrefix(IReadOnlyList<string[]> rows)
    {
        foreach (var cell in rows.SelectMany(r => r))
        {
            if (cell.Contains('€', StringComparison.Ordinal)) { return "€"; }
            if (cell.Contains('$', StringComparison.Ordinal)) { return "$"; }
        }
        return string.Empty;
    }
}
