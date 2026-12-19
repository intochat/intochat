namespace DigitalBrain.Rules;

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
