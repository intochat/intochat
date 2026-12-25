namespace IntoChat.Rules;

public abstract record Rule(string Name)
{
    public abstract bool Broken { get; }

    public abstract string Message { get; }
}

[Signal("rule.rejected")]
public sealed record Rejected(string Operation, string[] Rules, string[] Messages) : Signal;

public sealed class RuleViolationException(Rejected rejected) : Exception(string.Join(" ", rejected.Messages))
{
    public Rejected Rejected { get; } = rejected;
}

public static class Rules
{
    public static Rejected? Judge(string operation, params ReadOnlySpan<Rule> rules)
    {
        List<string> names = [];
        List<string> messages = [];
        foreach (var rule in rules)
        {
            if (!rule.Broken)
            {
                continue;
            }

            names.Add(rule.Name);
            messages.Add(rule.Message);
        }

        return names.Count == 0 ? null : new Rejected(operation, [.. names], [.. messages]);
    }
}
