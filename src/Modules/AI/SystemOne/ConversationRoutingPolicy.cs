namespace IntoChat.OS.Modules.AI.SystemOne;

internal static class ConversationRoutingPolicy
{
    private const string TargetAgentPrefix = "TargetAgent:";

    public static ConversationRouteDecision? TryMatchExplicitMention(string text, string[]? availableAgents)
    {
        if (!text.StartsWith('@') || availableAgents is not { Length: > 0 })
        {
            return null;
        }

        var token = text[1..].Split([' ', '\t', '\r', '\n', ':', ','], 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var match = availableAgents.FirstOrDefault(a => string.Equals(a, token, StringComparison.OrdinalIgnoreCase));
        return match is not null
            ? new ConversationRouteDecision("TargetAgent", TargetAgent: match, Confidence: 1.0, Model: "deterministic-mention")
            : null;
    }

    public static ConversationRouteDecision? TryMatchStandingOwnerRule(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return null; }
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith("Remember rule:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Preference:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Always ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Never ", StringComparison.OrdinalIgnoreCase))
        {
            return new ConversationRouteDecision("StandingOwnerRule", TargetAgent: null, Confidence: 0.95, Model: "deterministic-rule");
        }
        return null;
    }

    public static Dictionary<string, string?> BuildCriteria(string[]? availableAgents)
    {
        var criteria = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["DirectInoTurn"] = "General conversation or task for the default assistant",
            ["StandingOwnerRule"] = "Owner states a standing rule or preference to remember",
        };
        if (availableAgents is { Length: > 0 })
        {
            foreach (var agent in availableAgents)
            {
                criteria[$"{TargetAgentPrefix}{agent}"] = $"Route directly to specialist agent {agent}";
            }
        }

        return criteria;
    }

    public static ConversationRouteDecision ParseDecision(string label, double confidence, string model)
        => label.StartsWith(TargetAgentPrefix, StringComparison.OrdinalIgnoreCase)
            ? new ConversationRouteDecision("TargetAgent", TargetAgent: label[TargetAgentPrefix.Length..], Confidence: confidence, Model: model)
            : new ConversationRouteDecision(label, TargetAgent: null, Confidence: confidence, Model: model);
}
