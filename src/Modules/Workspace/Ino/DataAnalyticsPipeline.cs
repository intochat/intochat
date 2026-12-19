using System.Globalization;

namespace IntoChat.OS.Modules.Apps;

internal static class DataAnalyticsPipeline
{
    public static DataQueryResult Run(
        DataAnalyticsEngine.DatasetRecord dataset,
        string query,
        string chartKind,
        string sourceLabel,
        string sourceUri)
    {
        var columns = dataset.Columns;
        var workingRows = dataset.Rows.ToList();
        var numericColIndex = FindNumericColumnIndex(columns, workingRows);
        var labelColIndex = 0;

        if (DataQueryParser.TryExtractWherePredicate(query, columns, out var whereColIdx, out var op, out var rhs))
        {
            workingRows = workingRows.Where(row => EvaluateRowCondition(row, whereColIdx, op, rhs)).ToList();
        }

        var groupByColIdx = DataQueryParser.TryExtractGroupByColumn(query, columns);
        var chartTitle = dataset.Title;
        if (groupByColIdx >= 0 && groupByColIdx < columns.Length && numericColIndex >= 0)
        {
            (columns, workingRows, labelColIndex, numericColIndex, chartTitle) = ApplyGroupBy(dataset, query, columns, workingRows, groupByColIdx, numericColIndex);
        }
        else
        {
            workingRows = ApplyOrderAndLimit(query, workingRows, numericColIndex);
        }

        return BuildResult(dataset, columns, [.. workingRows], labelColIndex, numericColIndex, chartTitle, chartKind, sourceLabel, sourceUri);
    }

    private static (string[] Columns, List<string[]> Rows, int LabelIdx, int NumericIdx, string Title) ApplyGroupBy(
        DataAnalyticsEngine.DatasetRecord dataset,
        string query,
        string[] columns,
        List<string[]> workingRows,
        int groupByColIdx,
        int numericColIndex)
    {
        var aggFunc = DataQueryParser.InferAggregationFunction(query);
        var groupColName = columns[groupByColIdx];
        var valueColName = columns[numericColIndex];
        var grouped = workingRows
            .GroupBy(r => r[groupByColIdx], StringComparer.OrdinalIgnoreCase)
            .Select(g => AggregateGroup(g, numericColIndex, aggFunc, dataset.CurrencyPrefix))
            .OrderByDescending(g => g.Value)
            .ToList();

        return (
            [groupColName, "Count", $"{aggFunc}({valueColName})"],
            grouped.Select(g => new[] { g.Key, $"{g.Count}", g.Formatted }).ToList(),
            0,
            2,
            $"{dataset.Title} — {aggFunc} by {groupColName}");
    }

    private static (string Key, int Count, double Value, string Formatted) AggregateGroup(
        IGrouping<string, string[]> group,
        int numericColIndex,
        string aggFunc,
        string currencyPrefix)
    {
        var nums = group.Select(r => DataQueryParser.ParseNumber(r[numericColIndex])).ToArray();
        var aggVal = aggFunc switch
        {
            "AVG" => nums.Length > 0 ? nums.Average() : 0,
            "COUNT" => nums.Length,
            "MIN" => nums.Length > 0 ? nums.Min() : 0,
            "MAX" => nums.Length > 0 ? nums.Max() : 0,
            _ => nums.Sum(),
        };
        var formatted = aggFunc == "COUNT" ? $"{aggVal:N0}" : $"{currencyPrefix}{aggVal:N0}";
        return (group.Key, group.Count(), aggVal, formatted);
    }

    private static List<string[]> ApplyOrderAndLimit(string query, List<string[]> workingRows, int numericColIndex)
    {
        if (query.Contains(" ASC", StringComparison.OrdinalIgnoreCase) && numericColIndex >= 0)
        {
            workingRows = workingRows.OrderBy(r => DataQueryParser.ParseNumber(r[numericColIndex])).ToList();
        }

        var limitMatch = DataQueryParser.LimitRegex().Match(query);
        if (limitMatch.Success
            && int.TryParse(limitMatch.Groups["n"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var limit)
            && limit > 0
            && limit < workingRows.Count)
        {
            workingRows = workingRows.Take(limit).ToList();
        }
        return workingRows;
    }

    private static DataQueryResult BuildResult(
        DataAnalyticsEngine.DatasetRecord dataset,
        string[] columns,
        string[][] finalRows,
        int labelColIndex,
        int numericColIndex,
        string chartTitle,
        string chartKind,
        string sourceLabel,
        string sourceUri)
    {
        var points = finalRows
            .Select((r, idx) => new InoChartPoint(
                $"pt-{idx + 1}",
                r[labelColIndex],
                numericColIndex >= 0 && numericColIndex < r.Length ? DataQueryParser.ParseNumber(r[numericColIndex]) : idx + 1))
            .ToArray();

        var total = points.Sum(p => p.Value);
        var avg = points.Length > 0 ? points.Average(p => p.Value) : 0;
        var min = points.Length > 0 ? points.Min(p => p.Value) : 0;
        var max = points.Length > 0 ? points.Max(p => p.Value) : 0;

        var formattedTotal = $"{dataset.CurrencyPrefix}{total.ToString("N0", CultureInfo.InvariantCulture)}";
        var summary = $"Queried {finalRows.Length} {dataset.EntityLabel} totaling {formattedTotal} (avg {dataset.CurrencyPrefix}{avg.ToString("N0", CultureInfo.InvariantCulture)}, max {dataset.CurrencyPrefix}{max.ToString("N0", CultureInfo.InvariantCulture)}) from {sourceLabel}.";
        return new DataQueryResult(chartTitle, columns, finalRows, chartKind, points, summary, sourceUri, total, avg, min, max);
    }

    private static bool EvaluateRowCondition(string[] row, int colIdx, string op, string rhs)
    {
        if (colIdx < 0 || colIdx >= row.Length) { return true; }
        var cell = row[colIdx];
        if (double.TryParse(rhs.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Any, CultureInfo.InvariantCulture, out var rhsNum))
        {
            var cellNum = DataQueryParser.ParseNumber(cell);
            return op switch
            {
                ">" => cellNum > rhsNum,
                ">=" => cellNum >= rhsNum,
                "<" => cellNum < rhsNum,
                "<=" => cellNum <= rhsNum,
                "!=" or "<>" => Math.Abs(cellNum - rhsNum) > 0.001,
                _ => Math.Abs(cellNum - rhsNum) < 0.001,
            };
        }

        return op switch
        {
            "!=" or "<>" => !string.Equals(cell, rhs, StringComparison.OrdinalIgnoreCase),
            "LIKE" or "like" => cell.Contains(rhs.Trim('%'), StringComparison.OrdinalIgnoreCase),
            _ => string.Equals(cell, rhs, StringComparison.OrdinalIgnoreCase) || cell.Contains(rhs, StringComparison.OrdinalIgnoreCase),
        };
    }

    private static int FindNumericColumnIndex(string[] columns, IReadOnlyList<string[]> rows)
    {
        if (rows.Count == 0 || columns.Length == 0) { return -1; }
        for (var c = columns.Length - 1; c >= 0; c--)
        {
            if (rows.All(r => c < r.Length && DataQueryParser.HasNumericValue(r[c]))) { return c; }
        }
        return columns.Length - 1;
    }
}
