using System.Globalization;

namespace IntoChat.OS.Modules.ArtCraft;

internal static class GridCraftFormulaEvaluator
{
    public static string EvaluateCell(GridSheet sheet, string cellRef, HashSet<string>? visited = null)
    {
        var key = GridSheet.NormalizeRef(cellRef);
        if (!sheet.Cells.TryGetValue(key, out var cell)) { return string.Empty; }
        if (string.IsNullOrWhiteSpace(cell.Formula)) { return cell.RawValue ?? string.Empty; }
        visited ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!visited.Add(key)) { return "#REF!"; }
        try
        {
            return EvaluateExpression(sheet, cell.Formula.TrimStart('=').Trim(), visited);
        }
        finally
        {
            _ = visited.Remove(key);
        }
    }

    public static string EvaluateExpression(GridSheet sheet, string expr, HashSet<string>? visited = null)
    {
        visited ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var trimmed = expr.Trim();
        if (trimmed.Length == 0) { return string.Empty; }
        if (trimmed.StartsWith('"') && trimmed.EndsWith('"') && trimmed.Length >= 2) { return trimmed[1..^1]; }
        if (TryEvalFunction(sheet, trimmed, visited, out var fnResult)) { return fnResult; }
        if (TryEvalBinaryArithmetic(sheet, trimmed, visited, out var arith)) { return FormatNumber(arith); }
        if (GridSheet.TryParseRef(trimmed, out _, out _)) { return EvaluateCell(sheet, trimmed, visited); }
        return trimmed;
    }

    private static bool TryEvalFunction(GridSheet sheet, string expr, HashSet<string> visited, out string result)
    {
        result = string.Empty;
        var open = expr.IndexOf('(');
        if (open <= 0 || !expr.EndsWith(')')) { return false; }
        var fn = expr[..open].Trim().ToUpperInvariant();
        var args = SplitArgs(expr[(open + 1)..^1]);
        switch (fn)
        {
            case "SUM": result = FormatNumber(ExpandNumbers(sheet, args, visited).Sum()); return true;
            case "AVERAGE": var a = ExpandNumbers(sheet, args, visited); result = a.Count == 0 ? "0" : FormatNumber(a.Average()); return true;
            case "MIN": var mn = ExpandNumbers(sheet, args, visited); result = mn.Count == 0 ? "0" : FormatNumber(mn.Min()); return true;
            case "MAX": var mx = ExpandNumbers(sheet, args, visited); result = mx.Count == 0 ? "0" : FormatNumber(mx.Max()); return true;
            case "COUNT": result = ExpandNumbers(sheet, args, visited).Count.ToString(CultureInfo.InvariantCulture); return true;
            case "IF": result = EvalIf(sheet, args, visited); return true;
            case "SUMIF": result = FormatNumber(EvalSumIf(sheet, args, visited)); return true;
            case "SUMIFS": result = FormatNumber(EvalSumIfs(sheet, args, visited)); return true;
            default: return false;
        }
    }

    private static string EvalIf(GridSheet sheet, List<string> args, HashSet<string> visited)
    {
        if (args.Count < 2) { return "#VALUE!"; }
        var cond = EvalCondition(sheet, args[0], visited);
        return cond
            ? EvaluateExpression(sheet, args[1], visited)
            : (args.Count >= 3 ? EvaluateExpression(sheet, args[2], visited) : "FALSE");
    }

    private static double EvalSumIf(GridSheet sheet, List<string> args, HashSet<string> visited)
    {
        if (args.Count < 2) { return 0; }
        var criteriaRange = ExpandRange(args[0]);
        var criteria = EvaluateExpression(sheet, args[1], visited);
        var sumRange = args.Count >= 3 ? ExpandRange(args[2]) : criteriaRange;
        var total = 0.0;
        for (var i = 0; i < Math.Min(criteriaRange.Count, sumRange.Count); i++)
        {
            if (MatchesCriteria(EvaluateCell(sheet, criteriaRange[i], visited), criteria)
                && TryParseDouble(EvaluateCell(sheet, sumRange[i], visited), out var num))
            {
                total += num;
            }
        }
        return total;
    }

    private static double EvalSumIfs(GridSheet sheet, List<string> args, HashSet<string> visited)
    {
        if (args.Count < 3 || args.Count % 2 == 0) { return 0; }
        var sumRange = ExpandRange(args[0]);
        var pairs = new List<(List<string> Range, string Criteria)>();
        for (var i = 1; i + 1 < args.Count; i += 2)
        {
            pairs.Add((ExpandRange(args[i]), EvaluateExpression(sheet, args[i + 1], visited)));
        }
        var total = 0.0;
        for (var idx = 0; idx < sumRange.Count; idx++)
        {
            var match = true;
            foreach (var (range, criteria) in pairs)
            {
                if (idx >= range.Count || !MatchesCriteria(EvaluateCell(sheet, range[idx], visited), criteria))
                {
                    match = false;
                    break;
                }
            }
            if (match && TryParseDouble(EvaluateCell(sheet, sumRange[idx], visited), out var num)) { total += num; }
        }
        return total;
    }

    private static bool EvalCondition(GridSheet sheet, string cond, HashSet<string> visited)
    {
        foreach (var op in new[] { ">=", "<=", "<>", "!=", "=", ">", "<" })
        {
            var idx = cond.IndexOf(op, StringComparison.Ordinal);
            if (idx <= 0) { continue; }
            var left = EvaluateExpression(sheet, cond[..idx], visited);
            var right = EvaluateExpression(sheet, cond[(idx + op.Length)..], visited);
            return CompareValues(left, right, op);
        }
        var val = EvaluateExpression(sheet, cond, visited);
        return string.Equals(val, "TRUE", StringComparison.OrdinalIgnoreCase) || (TryParseDouble(val, out var n) && n != 0);
    }

    private static bool MatchesCriteria(string cellValue, string criteria)
    {
        foreach (var op in new[] { ">=", "<=", "<>", "!=", "=", ">", "<" })
        {
            if (criteria.StartsWith(op, StringComparison.Ordinal))
            {
                return CompareValues(cellValue, criteria[op.Length..].Trim(), op);
            }
        }
        return string.Equals(cellValue.Trim(), criteria.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool CompareValues(string left, string right, string op)
    {
        var cmp = TryParseDouble(left, out var lNum) && TryParseDouble(right, out var rNum)
            ? lNum.CompareTo(rNum)
            : string.Compare(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
        return op switch
        {
            "=" => cmp == 0,
            "<>" or "!=" => cmp != 0,
            ">" => cmp > 0,
            "<" => cmp < 0,
            ">=" => cmp >= 0,
            "<=" => cmp <= 0,
            _ => false,
        };
    }

    private static bool TryEvalBinaryArithmetic(GridSheet sheet, string expr, HashSet<string> visited, out double result)
    {
        result = 0;
        char[][] opGroups = [['+', '-'], ['*', '/']];
        foreach (var ops in opGroups)
        {
            var depth = 0;
            for (var i = expr.Length - 1; i > 0; i--)
            {
                if (expr[i] == ')') { depth++; }
                else if (expr[i] == '(') { depth--; }
                else if (depth == 0 && ops.Contains(expr[i]))
                {
                    if (!TryParseDouble(EvaluateExpression(sheet, expr[..i], visited), out var l)
                        || !TryParseDouble(EvaluateExpression(sheet, expr[(i + 1)..], visited), out var r))
                    {
                        return false;
                    }
                    result = expr[i] switch { '+' => l + r, '-' => l - r, '*' => l * r, '/' => r == 0 ? 0 : l / r, _ => 0 };
                    return true;
                }
            }
        }
        return false;
    }

    private static List<double> ExpandNumbers(GridSheet sheet, List<string> args, HashSet<string> visited)
    {
        var nums = new List<double>();
        foreach (var arg in args)
        {
            if (arg.Contains(':', StringComparison.Ordinal))
            {
                foreach (var cellRef in ExpandRange(arg))
                {
                    if (TryParseDouble(EvaluateCell(sheet, cellRef, visited), out var n)) { nums.Add(n); }
                }
            }
            else if (TryParseDouble(EvaluateExpression(sheet, arg, visited), out var n))
            {
                nums.Add(n);
            }
        }
        return nums;
    }

    private static List<string> ExpandRange(string range)
    {
        var parts = range.Split(':', 2);
        if (parts.Length != 2
            || !GridSheet.TryParseRef(parts[0], out var c1, out var r1)
            || !GridSheet.TryParseRef(parts[1], out var c2, out var r2))
        {
            return [GridSheet.NormalizeRef(range)];
        }
        var refs = new List<string>();
        for (var r = Math.Min(r1, r2); r <= Math.Max(r1, r2); r++)
        {
            for (var c = Math.Min(c1, c2); c <= Math.Max(c1, c2); c++) { refs.Add(GridSheet.FormatRef(c, r)); }
        }
        return refs;
    }

    private static List<string> SplitArgs(string raw)
    {
        var args = new List<string>();
        var depth = 0;
        var inQuotes = false;
        var start = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '"') { inQuotes = !inQuotes; }
            else if (!inQuotes && raw[i] == '(') { depth++; }
            else if (!inQuotes && raw[i] == ')') { depth--; }
            else if (!inQuotes && depth == 0 && raw[i] == ',')
            {
                args.Add(raw[start..i].Trim());
                start = i + 1;
            }
        }
        if (start <= raw.Length) { args.Add(raw[start..].Trim()); }
        return args;
    }

    private static bool TryParseDouble(string? text, out double value)
        => double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static string FormatNumber(double value) => value.ToString("G15", CultureInfo.InvariantCulture);
}
