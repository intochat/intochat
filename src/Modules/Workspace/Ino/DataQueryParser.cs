using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.Apps;

internal static partial class DataQueryParser
{
    public static string? TryExtractDatasetFileToken(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return null; }
        var match = DatasetFileRegex().Match(text);
        if (match.Success) { return match.Groups["file"].Value.Trim('"', '\'', '`', ',', ';', ')'); }
        var fromMatch = FromTableRegex().Match(text);
        return fromMatch.Success ? fromMatch.Groups["table"].Value.Trim('"', '\'', '`', ',', ';', ')') : null;
    }

    public static bool TryExtractWherePredicate(string query, string[] columns, out int colIdx, out string op, out string rhs)
    {
        colIdx = -1;
        op = "=";
        rhs = string.Empty;
        var match = WhereClauseRegex().Match(query);
        if (!match.Success) { return false; }

        var colName = match.Groups["col"].Value.Trim();
        op = match.Groups["op"].Value.Trim();
        rhs = match.Groups["val"].Value.Trim().Trim('\'', '"');
        colIdx = Array.FindIndex(columns, c => string.Equals(c, colName, StringComparison.OrdinalIgnoreCase));
        return colIdx >= 0;
    }

    public static int TryExtractGroupByColumn(string query, string[] columns)
    {
        var match = GroupByRegex().Match(query);
        if (match.Success)
        {
            var idx = Array.FindIndex(columns, c => string.Equals(c, match.Groups["col"].Value.Trim(), StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) { return idx; }
        }

        if (new[] { "group", "sum", "total", "average", "breakdown" }.Any(k => query.Contains(k, StringComparison.OrdinalIgnoreCase)))
        {
            for (var i = 0; i < columns.Length; i++)
            {
                if (query.Contains($"by {columns[i]}", StringComparison.OrdinalIgnoreCase)) { return i; }
            }
        }
        return -1;
    }

    public static string InferAggregationFunction(string query) => query switch
    {
        var q when q.Contains("AVG(", StringComparison.OrdinalIgnoreCase) || q.Contains("average", StringComparison.OrdinalIgnoreCase) => "AVG",
        var q when q.Contains("COUNT(", StringComparison.OrdinalIgnoreCase) || q.Contains("count by", StringComparison.OrdinalIgnoreCase) => "COUNT",
        var q when q.Contains("MIN(", StringComparison.OrdinalIgnoreCase) => "MIN",
        var q when q.Contains("MAX(", StringComparison.OrdinalIgnoreCase) => "MAX",
        _ => "SUM",
    };

    public static string InferChartKind(string queryOrPrompt) => queryOrPrompt switch
    {
        var q when q.Contains("pie", StringComparison.OrdinalIgnoreCase) => "pie",
        var q when q.Contains("line", StringComparison.OrdinalIgnoreCase) => "line",
        _ => "bar",
    };

    public static bool HasNumericValue(string cell)
        => !string.IsNullOrWhiteSpace(cell) && double.TryParse(CleanNumericString(cell), NumberStyles.Any, CultureInfo.InvariantCulture, out _);

    public static double ParseNumber(string? cell)
        => !string.IsNullOrWhiteSpace(cell) && double.TryParse(CleanNumericString(cell), NumberStyles.Any, CultureInfo.InvariantCulture, out var val) ? val : 0;

    public static string[] SplitDelimitedLine(string line, char separator)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        foreach (var ch in line)
        {
            if (ch == '"') { inQuotes = !inQuotes; }
            else if (ch == separator && !inQuotes) { result.Add(current.ToString().Trim()); current.Clear(); }
            else { current.Append(ch); }
        }

        result.Add(current.ToString().Trim());
        return [.. result];
    }

    private static string CleanNumericString(string raw)
        => new(raw.Where(ch => char.IsDigit(ch) || ch is '.' or '-').ToArray());

    [GeneratedRegex(@"(?<file>(?:/work/)?(?:[a-zA-Z0-9_\-\.]+/)*[a-zA-Z0-9_\-\.]+\.(?:csv|tsv|json))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    public static partial Regex DatasetFileRegex();

    [GeneratedRegex(@"\b(?:FROM|OF|FOR)\s+(?<table>[a-zA-Z0-9_\-\./]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    public static partial Regex FromTableRegex();

    [GeneratedRegex(@"\bWHERE\s+(?<col>[a-zA-Z0-9_]+)\s*(?<op>>=|<=|!=|<>|=|>|<|LIKE)\s*(?<val>'[^']*'|""[^""]*""|[^\s;]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    public static partial Regex WhereClauseRegex();

    [GeneratedRegex(@"\bGROUP\s+BY\s+(?<col>[a-zA-Z0-9_]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    public static partial Regex GroupByRegex();

    [GeneratedRegex(@"\bLIMIT\s+(?<n>\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    public static partial Regex LimitRegex();

    [GeneratedRegex(@"(?<label>[A-Za-z][A-Za-z0-9#+\- ]{0,24}?)\s*[:=]\s*(?<val>[€$]?\d+(?:[.,]\d+)?)", RegexOptions.Compiled)]
    public static partial Regex InlineKeyValueRegex();
}
