using System.Globalization;

namespace DigitalBrain.Limits;

public sealed class PolicyGrammarException : Exception
{
    public PolicyGrammarException(string message) : base(message) { }
    public PolicyGrammarException(string message, Exception innerException) : base(message, innerException) { }
}

public static class PolicyGrammar
{
    public static PolicyRule Parse(
        string id, string action, string measure, string window, decimal limit,
        string? conditionFact, string? conditionOp, string? conditionValue,
        ActionDescriptor declared, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(clock);
        if (string.IsNullOrWhiteSpace(id)) { throw new PolicyGrammarException("grammar: rule id must not be empty."); }
        if (string.IsNullOrWhiteSpace(action) || !HasActionShape(action) || !string.Equals(action, declared.Name, StringComparison.Ordinal))
        {
            throw new PolicyGrammarException($"grammar: action '{action}' does not match declared action '{declared.Name}'.");
        }
        var parsedMeasure = ParseMeasure(measure, declared);
        var parsedWindow = PolicyWindowParser.Parse(window);
        if (limit < 0m) { throw new PolicyGrammarException($"grammar: limit '{limit}' must be non-negative."); }
        var condition = ParseCondition(conditionFact, conditionOp, conditionValue);
        var provisional = new PolicyRule(id, action, parsedMeasure, parsedWindow, limit, condition, string.Empty, clock.GetUtcNow());
        return provisional with { Text = Render(provisional, declared) };
    }

    public static string Render(PolicyRule rule, ActionDescriptor declared)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(declared);
        if (!string.Equals(rule.Action, declared.Name, StringComparison.Ordinal) || !HasActionShape(rule.Action))
        {
            throw new PolicyGrammarException($"grammar: action '{rule.Action}' does not match declared action '{declared.Name}'.");
        }
        if (rule.Limit < 0m) { throw new PolicyGrammarException($"grammar: limit '{rule.Limit}' must be non-negative."); }
        var unit = ResolveUnit(rule.Measure, declared);
        var sentence = $"Allow at most {rule.Limit.ToString("G29", CultureInfo.InvariantCulture)} {unit} of {declared.Description} per {PolicyWindowParser.Render(rule.Window)}";
        if (rule.Condition is { } c)
        {
            if (string.IsNullOrWhiteSpace(c.Fact) || c.Value is null || !Enum.IsDefined(c.Op))
            {
                throw new PolicyGrammarException("grammar: condition requires a non-empty fact, a valid operator and a value.");
            }
            sentence += $" when {c.Fact} {c.Op} {c.Value}";
        }
        return sentence;
    }

    private static string ResolveUnit(PolicyMeasure measure, ActionDescriptor declared) => measure switch
    {
        PolicyMeasure.Count => "count",
        PolicyMeasure.Sum when !string.IsNullOrWhiteSpace(declared.AmountUnit) => declared.AmountUnit!,
        PolicyMeasure.Sum => throw new PolicyGrammarException($"grammar: measure Sum requires an AmountUnit on action '{declared.Name}'."),
        _ => throw new PolicyGrammarException($"grammar: unknown measure '{measure}'."),
    };

    private static bool HasActionShape(string action)
    {
        var dot = action.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 && dot < action.Length - 1 && !action.StartsWith('.') && !action.EndsWith('.');
    }

    private static PolicyMeasure ParseMeasure(string measure, ActionDescriptor declared)
    {
        if (string.IsNullOrWhiteSpace(measure)
            || int.TryParse(measure, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            || !Enum.TryParse<PolicyMeasure>(measure, ignoreCase: true, out var parsed)
            || !Enum.IsDefined(parsed))
        {
            throw new PolicyGrammarException($"grammar: unknown measure '{measure}'.");
        }
        if (parsed == PolicyMeasure.Sum && string.IsNullOrWhiteSpace(declared.AmountUnit))
        {
            throw new PolicyGrammarException($"grammar: measure Sum requires an AmountUnit on action '{declared.Name}'.");
        }
        return parsed;
    }

    private static PolicyCondition? ParseCondition(string? fact, string? op, string? value)
    {
        if (string.IsNullOrEmpty(fact) && string.IsNullOrEmpty(op) && string.IsNullOrEmpty(value)) { return null; }
        if (string.IsNullOrWhiteSpace(fact) || string.IsNullOrWhiteSpace(op) || value is null)
        {
            throw new PolicyGrammarException("grammar: condition requires fact, op and value.");
        }
        if (int.TryParse(op, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            || !Enum.TryParse<PolicyOp>(op, ignoreCase: true, out var parsedOp)
            || !Enum.IsDefined(parsedOp))
        {
            throw new PolicyGrammarException($"grammar: unknown condition operator '{op}'.");
        }
        return new PolicyCondition(fact, parsedOp, value);
    }
}
