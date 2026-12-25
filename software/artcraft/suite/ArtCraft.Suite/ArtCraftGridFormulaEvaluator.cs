using System.Globalization;

namespace ArtCraft.Suite;

internal static class ArtCraftGridFormulaEvaluator
{
    public static (string Summary, string? OutputPath, Dictionary<string, string>? Data) ApplyTool(
        string tool,
        IReadOnlyDictionary<string, string> p,
        ArtCraftStudioStateDocument state)
    {
        if (string.Equals(tool, "sheet.setCell", StringComparison.OrdinalIgnoreCase))
        {
            var cell = (ReadString(p, "cell") ?? "A1").ToUpperInvariant();
            var raw = ReadString(p, "value") ?? ReadString(p, "formula") ?? string.Empty;
            state.Cells[cell] = raw;
            var evaluated = Evaluate(raw, state.Cells);
            state.ComputedValues[cell] = evaluated;
            return ($"Set {cell} = {evaluated}", null, new() { ["cell"] = cell, ["raw"] = raw, ["value"] = evaluated });
        }

        if (string.Equals(tool, "sheet.evaluateFormula", StringComparison.OrdinalIgnoreCase))
        {
            var formula = ReadString(p, "formula") ?? "=0";
            var evaluated = Evaluate(formula, state.Cells);
            return ($"Evaluated {formula} -> {evaluated}", null, new() { ["formula"] = formula, ["value"] = evaluated });
        }

        if (string.Equals(tool, "sheet.readRange", StringComparison.OrdinalIgnoreCase))
        {
            var range = ReadString(p, "range") ?? "A1:C3";
            var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var cell in ExpandRange(range))
            {
                if (state.Cells.TryGetValue(cell, out var raw))
                {
                    data[cell] = Evaluate(raw, state.Cells);
                }
            }

            return ($"Read range {range} ({data.Count} populated cells)", null, data);
        }

        var recalculated = RecalculateAll(state.Cells);
        state.ComputedValues.Clear();
        foreach (var (k, v) in recalculated)
        {
            state.ComputedValues[k] = v;
        }

        return ($"Recalculated {recalculated.Count} cells", null, recalculated);
    }

    private static string? ReadString(IReadOnlyDictionary<string, string> parameters, string key)
        => parameters.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val.Trim() : null;

    public static string Evaluate(string raw, IReadOnlyDictionary<string, string> cells, int depth = 0)
    {
        if (string.IsNullOrWhiteSpace(raw) || !raw.StartsWith('=') || depth > 12)
        {
            return raw;
        }

        var expr = raw[1..].Trim();
        if (TryEvaluateAggregate(expr, cells, depth, out var agg))
        {
            return agg.ToString("G15", CultureInfo.InvariantCulture);
        }

        return TryEvaluateArithmetic(expr, cells, depth, out var value)
            ? value.ToString("G15", CultureInfo.InvariantCulture)
            : raw;
    }

    public static Dictionary<string, string> RecalculateAll(IReadOnlyDictionary<string, string> cells)
    {
        var computed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, val) in cells)
        {
            computed[key.ToUpperInvariant()] = Evaluate(val, cells);
        }

        return computed;
    }

    public static List<string> ExpandRange(string range)
    {
        var parts = range.Split(':', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2
            || !TryParseCellRef(parts[0], out var c1, out var r1)
            || !TryParseCellRef(parts[1], out var c2, out var r2))
        {
            return [range.Trim().ToUpperInvariant()];
        }

        var result = new List<string>();
        for (var col = Math.Min(c1, c2); col <= Math.Max(c1, c2); col++)
        {
            for (var row = Math.Min(r1, r2); row <= Math.Max(r1, r2); row++)
            {
                result.Add($"{(char)('A' + col)}{row}");
            }
        }

        return result;
    }

    private static bool TryEvaluateAggregate(string expr, IReadOnlyDictionary<string, string> cells, int depth, out double result)
    {
        result = 0;
        var isSum = expr.StartsWith("SUM(", StringComparison.OrdinalIgnoreCase);
        var isAvg = expr.StartsWith("AVG(", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("AVERAGE(", StringComparison.OrdinalIgnoreCase);
        if ((!isSum && !isAvg) || !expr.EndsWith(')'))
        {
            return false;
        }

        var inner = expr[(expr.IndexOf('(') + 1)..^1];
        var values = CollectArgumentValues(inner, cells, depth);
        if (values.Count == 0)
        {
            return true;
        }

        var sum = values.Sum();
        result = isAvg ? sum / values.Count : sum;
        return true;
    }

    private static List<double> CollectArgumentValues(string inner, IReadOnlyDictionary<string, string> cells, int depth)
    {
        var values = new List<double>();
        foreach (var token in inner.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var refs = token.Contains(':') ? ExpandRange(token) : [token];
            foreach (var item in refs)
            {
                if (TryResolveNumber(item, cells, depth, out var num))
                {
                    values.Add(num);
                }
            }
        }

        return values;
    }

    private static bool TryEvaluateArithmetic(string expr, IReadOnlyDictionary<string, string> cells, int depth, out double result)
    {
        result = 0;
        foreach (var op in new[] { '+', '-', '*', '/' })
        {
            var idx = expr.LastIndexOf(op);
            if (idx <= 0 || idx >= expr.Length - 1)
            {
                continue;
            }

            if (!TryEvaluateArithmetic(expr[..idx].Trim(), cells, depth, out var left)
                || !TryEvaluateArithmetic(expr[(idx + 1)..].Trim(), cells, depth, out var right))
            {
                continue;
            }

            result = op switch
            {
                '+' => left + right,
                '-' => left - right,
                '*' => left * right,
                '/' => right == 0 ? 0 : left / right,
                _ => 0,
            };
            return true;
        }

        return TryResolveNumber(expr, cells, depth, out result);
    }

    private static bool TryResolveNumber(string token, IReadOnlyDictionary<string, string> cells, int depth, out double value)
    {
        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        if (cells.TryGetValue(token.Trim().ToUpperInvariant(), out var raw))
        {
            var evaluated = Evaluate(raw, cells, depth + 1);
            return double.TryParse(evaluated, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        value = 0;
        return false;
    }

    private static bool TryParseCellRef(string token, out int col, out int row)
    {
        col = 0;
        row = 0;
        var trimmed = token.Trim().ToUpperInvariant();
        if (trimmed.Length < 2 || trimmed[0] < 'A' || trimmed[0] > 'Z')
        {
            return false;
        }

        col = trimmed[0] - 'A';
        return int.TryParse(trimmed[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out row) && row > 0;
    }
}
