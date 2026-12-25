namespace IntoChat.Assistant;

public sealed record CapabilityGapAdvisory(
    bool HasGap,
    string[] MissingCapabilities,
    string? Guidance);

public sealed class CapabilityGapAdvisor
{
    public CapabilityGapAdvisory Evaluate(
        CognitivePreflightResult preflight,
        IReadOnlyCollection<string>? requiredCapabilities = null)
    {
        ArgumentNullException.ThrowIfNull(preflight);
        if (requiredCapabilities is null || requiredCapabilities.Count == 0)
        {
            return new CapabilityGapAdvisory(false, [], null);
        }

        var active = new HashSet<string>(preflight.ActiveSkillIds, StringComparer.OrdinalIgnoreCase);
        var missing = requiredCapabilities
            .Where(c => !string.IsNullOrWhiteSpace(c) && !active.Contains(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (missing.Length == 0)
        {
            return new CapabilityGapAdvisory(false, [], null);
        }

        var guidance = $"Missing active skills/capabilities for this turn: {string.Join(", ", missing)}.";
        return new CapabilityGapAdvisory(true, missing, guidance);
    }
}
