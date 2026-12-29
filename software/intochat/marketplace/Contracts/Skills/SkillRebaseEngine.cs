namespace IntoChat.Software.Marketplace.Contracts.Skills;

internal static class SkillRebaseEngine
{
    public static DeclarativeSkill Resolve(DeclarativeSkill upstream, SkillPatch? patch)
    {
        ArgumentNullException.ThrowIfNull(upstream);
        if (patch is null || !string.Equals(patch.BaseSkillId, upstream.SkillId, StringComparison.Ordinal))
        {
            return upstream;
        }

        return upstream with
        {
            Title = string.IsNullOrWhiteSpace(patch.Title) ? upstream.Title : patch.Title,
            Version = $"{upstream.Version}+overlay",
            Steps = MergeSteps(upstream.Steps, patch.ReplaceSteps, patch.AppendSteps),
            Rules = MergeRules(upstream.Rules, patch.AddedRules),
        };
    }

    private static SkillStep[] MergeSteps(SkillStep[] upstreamSteps, SkillStep[]? replaceSteps, SkillStep[]? appendSteps)
    {
        Dictionary<string, SkillStep>? replacements = null;
        if (replaceSteps is { Length: > 0 })
        {
            replacements = new Dictionary<string, SkillStep>(replaceSteps.Length, StringComparer.Ordinal);
            foreach (var step in replaceSteps)
            {
                if (!string.IsNullOrWhiteSpace(step.Id))
                {
                    replacements[step.Id] = step;
                }
            }
        }

        var resolved = new List<SkillStep>(upstreamSteps.Length + (appendSteps?.Length ?? 0));
        foreach (var step in upstreamSteps)
        {
            resolved.Add(replacements is not null && replacements.TryGetValue(step.Id, out var replacement)
                ? replacement
                : step);
        }

        if (appendSteps is { Length: > 0 })
        {
            resolved.AddRange(appendSteps);
        }

        return [.. resolved];
    }

    private static string[] MergeRules(string[] upstreamRules, string[]? addedRules)
    {
        var merged = new List<string>(upstreamRules.Length + (addedRules?.Length ?? 0));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in upstreamRules)
        {
            if (seen.Add(rule))
            {
                merged.Add(rule);
            }
        }

        if (addedRules is { Length: > 0 })
        {
            foreach (var rule in addedRules)
            {
                if (!string.IsNullOrWhiteSpace(rule) && seen.Add(rule))
                {
                    merged.Add(rule);
                }
            }
        }

        return [.. merged];
    }
}
