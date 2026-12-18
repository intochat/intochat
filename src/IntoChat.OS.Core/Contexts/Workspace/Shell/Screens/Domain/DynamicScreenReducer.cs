using System.Globalization;

namespace IntoChat.OS.Modules.Flutter.Screens;

/// <summary>
/// Stateless reducer for <see cref="DynamicScreenNeuron"/> actions and initial state extraction.
/// </summary>
internal static class DynamicScreenReducer
{
    public static Dictionary<string, string> ExtractInitialValues(ComposedNodeSpec[] nodes)
    {
        var initialValues = new Dictionary<string, string>(StringComparer.Ordinal);
        CollectValues(nodes, initialValues);
        return initialValues;
    }

    private static void CollectValues(ComposedNodeSpec[] nodes, Dictionary<string, string> values)
    {
        foreach (var node in nodes)
        {
            if (!node.Component.StartsWith("Control/", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(node.Value))
            {
                var key = NormalizeBindKey(node.BindPath) ?? node.Key;
                values[key] = node.Value;
            }

            if (node.Children is { Length: > 0 })
            {
                CollectValues(node.Children, values);
            }
        }
    }

    internal static string? NormalizeBindKey(string? bindPath)
    {
        if (string.IsNullOrWhiteSpace(bindPath))
        {
            return null;
        }

        var trimmed = bindPath.Trim();
        if (trimmed.StartsWith("$/", StringComparison.Ordinal))
        {
            trimmed = trimmed[2..];
        }
        else if (trimmed.StartsWith('$'))
        {
            trimmed = trimmed[1..];
        }

        return trimmed.Length > 0 ? trimmed : null;
    }

    public static DynamicScreenState Apply(DynamicScreenState state, ActionBinding binding, string? value)
    {
        var values = state.Values is not null
            ? new Dictionary<string, string>(state.Values, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

        var op = binding.Operation.Trim();
        var arg = !string.IsNullOrWhiteSpace(value) ? value.Trim() : binding.Argument?.Trim();

        if (op.Equals("calc.digit", StringComparison.OrdinalIgnoreCase)
            || op.Equals("digit", StringComparison.OrdinalIgnoreCase)
            || op.Equals("append", StringComparison.OrdinalIgnoreCase))
        {
            ApplyDigit(values, arg ?? "0");
        }
        else if (op.Equals("calc.op", StringComparison.OrdinalIgnoreCase)
            || op.Equals("op", StringComparison.OrdinalIgnoreCase)
            || op.Equals("operator", StringComparison.OrdinalIgnoreCase))
        {
            ApplyOperator(values, arg ?? "+");
        }
        else if (op.Equals("calc.equals", StringComparison.OrdinalIgnoreCase)
            || op.Equals("equals", StringComparison.OrdinalIgnoreCase)
            || op.Equals("evaluate", StringComparison.OrdinalIgnoreCase))
        {
            ApplyEquals(values);
        }
        else if (op.Equals("calc.clear", StringComparison.OrdinalIgnoreCase)
            || op.Equals("clear", StringComparison.OrdinalIgnoreCase)
            || op.Equals("reset", StringComparison.OrdinalIgnoreCase))
        {
            values["display"] = "0";
            values.Remove("accumulator");
            values.Remove("operator");
            values["resetNext"] = "false";
        }
        else if (op.Equals("calc.backspace", StringComparison.OrdinalIgnoreCase)
            || op.Equals("backspace", StringComparison.OrdinalIgnoreCase))
        {
            var current = values.GetValueOrDefault("display", "0");
            values["display"] = current.Length <= 1 ? "0" : current[..^1];
        }
        else if (op.StartsWith("state.set:", StringComparison.OrdinalIgnoreCase))
        {
            var targetKey = NormalizeBindKey(op["state.set:".Length..].Trim());
            if (targetKey is not null)
            {
                values[targetKey] = arg ?? string.Empty;
            }
        }
        else if (op.Equals("state.set", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(binding.Argument))
        {
            var targetKey = NormalizeBindKey(binding.Argument) ?? binding.Argument.Trim();
            values[targetKey] = value ?? string.Empty;
        }

        return state with
        {
            LastActionKey = binding.ActionKey,
            LastActionStatus = $"dispatched:{binding.TargetContract}.{binding.Operation}",
            Values = values,
        };
    }

    private static void ApplyDigit(Dictionary<string, string> values, string token)
    {
        var current = values.GetValueOrDefault("display", "0");
        var resetNext = string.Equals(values.GetValueOrDefault("resetNext"), "true", StringComparison.Ordinal);
        if (resetNext || string.Equals(current, "Error", StringComparison.Ordinal))
        {
            current = token == "." ? "0." : token;
            values["resetNext"] = "false";
        }
        else if (token == ".")
        {
            if (!current.Contains('.', StringComparison.Ordinal))
            {
                current += ".";
            }
        }
        else if (current == "0")
        {
            current = token;
        }
        else
        {
            current += token;
        }

        values["display"] = current;
    }

    private static void ApplyOperator(Dictionary<string, string> values, string op)
    {
        var current = values.GetValueOrDefault("display", "0");
        if (values.TryGetValue("operator", out var pendingOp)
            && !string.IsNullOrWhiteSpace(pendingOp)
            && !string.Equals(values.GetValueOrDefault("resetNext"), "true", StringComparison.Ordinal)
            && values.TryGetValue("accumulator", out var accStr))
        {
            current = EvaluateBinary(accStr, pendingOp, current);
            values["display"] = current;
        }

        values["accumulator"] = current;
        values["operator"] = op;
        values["resetNext"] = "true";
    }

    private static void ApplyEquals(Dictionary<string, string> values)
    {
        var current = values.GetValueOrDefault("display", "0");
        if (values.TryGetValue("operator", out var pendingOp)
            && !string.IsNullOrWhiteSpace(pendingOp)
            && values.TryGetValue("accumulator", out var accStr))
        {
            values["display"] = EvaluateBinary(accStr, pendingOp, current);
            values.Remove("operator");
            values.Remove("accumulator");
            values["resetNext"] = "true";
        }
    }

    private static string EvaluateBinary(string leftText, string op, string rightText)
    {
        if (!double.TryParse(leftText, NumberStyles.Float, CultureInfo.InvariantCulture, out var left)
            || !double.TryParse(rightText, NumberStyles.Float, CultureInfo.InvariantCulture, out var right))
        {
            return "Error";
        }

        double result;
        switch (op.Trim())
        {
            case "+":
                result = left + right;
                break;
            case "-":
            case "−":
                result = left - right;
                break;
            case "*":
            case "×":
            case "x":
                result = left * right;
                break;
            case "/":
            case "÷":
                if (Math.Abs(right) < double.Epsilon)
                {
                    return "Error";
                }
                result = left / right;
                break;
            default:
                return rightText;
        }

        if (double.IsNaN(result) || double.IsInfinity(result))
        {
            return "Error";
        }

        return result.ToString("G12", CultureInfo.InvariantCulture);
    }
}
