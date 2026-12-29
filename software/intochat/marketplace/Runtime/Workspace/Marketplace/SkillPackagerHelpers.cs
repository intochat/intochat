using System.Text.RegularExpressions;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Marketplace;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static partial class SkillPackagerHelpers
{
    public static (string NormalizedId, string Publisher, string Slug) NormalizeSkillIdentity(string rawSkillId, string defaultPublisher)
    {
        var trimmed = rawSkillId.Trim().TrimStart('@');
        var slash = trimmed.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && slash + 1 < trimmed.Length)
        {
            var pub = trimmed[..slash].Trim().ToLowerInvariant();
            var slg = trimmed[(slash + 1)..].Trim().ToLowerInvariant();
            return ($"{pub}/{slg}", pub, slg);
        }
        var normalizedPub = (string.IsNullOrWhiteSpace(defaultPublisher) ? "owner" : defaultPublisher).Trim().TrimStart('@').ToLowerInvariant();
        var normalizedSlug = trimmed.ToLowerInvariant();
        return ($"{normalizedPub}/{normalizedSlug}", normalizedPub, normalizedSlug);
    }

    public static bool MatchesSlug(string? value, string slug)
        => !string.IsNullOrWhiteSpace(value)
           && (string.Equals(value.Trim(), slug, StringComparison.OrdinalIgnoreCase) || value.Contains(slug, StringComparison.OrdinalIgnoreCase));

    public static HashSet<string> CollectSkillPrefixes(string slug, SoftwareBehaviorScript[] scripts)
    {
        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { slug };
        foreach (var part in slug.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length >= 6) { prefixes.Add(part); }
        }
        foreach (var s in scripts)
        {
            if (!string.IsNullOrWhiteSpace(s.ScriptId))
            {
                var slash = s.ScriptId.IndexOf('/', StringComparison.Ordinal);
                if (slash > 0) { prefixes.Add(s.ScriptId[..slash].Trim()); }
            }
        }
        return prefixes;
    }

    public static bool MatchesSkillAnchorOrToken(string? value, string normalizedSkillId, string slug, HashSet<string> prefixes)
    {
        if (string.IsNullOrWhiteSpace(value)) { return false; }
        var v = value.Trim();
        if (string.Equals(v, normalizedSkillId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(v, $"skill:{normalizedSkillId}", StringComparison.OrdinalIgnoreCase)
            || string.Equals(v, slug, StringComparison.OrdinalIgnoreCase)
            || string.Equals(v, $"skill:{slug}", StringComparison.OrdinalIgnoreCase)
            || v.Contains(normalizedSkillId, StringComparison.OrdinalIgnoreCase)
            || v.Contains(slug, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        foreach (var prefix in prefixes)
        {
            if (v.StartsWith($"zettel:{prefix}-", StringComparison.OrdinalIgnoreCase) || v.StartsWith($"zettel:{prefix}:", StringComparison.OrdinalIgnoreCase)
                || v.StartsWith($"{prefix}-", StringComparison.OrdinalIgnoreCase) || v.StartsWith($"{prefix}:", StringComparison.OrdinalIgnoreCase)
                || v.StartsWith($"rule:{prefix}-", StringComparison.OrdinalIgnoreCase) || v.StartsWith($"skill:{prefix}", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static bool MatchesSkillZettel(GiExportedZettel zettel, string normalizedSkillId, string slug, HashSet<string> prefixes)
        => MatchesSkillAnchorOrToken(zettel.EnvironmentAnchor, normalizedSkillId, slug, prefixes)
           || MatchesSkillAnchorOrToken(zettel.KnotId, normalizedSkillId, slug, prefixes)
           || (zettel.TiedKnotIds ?? []).Any(t => !string.IsNullOrWhiteSpace(t) && t.StartsWith("skill:", StringComparison.OrdinalIgnoreCase)
               && MatchesSkillAnchorOrToken(t, normalizedSkillId, slug, prefixes));

    public static bool MatchesSkillRule(GiExportedRule rule, string normalizedSkillId, string slug, HashSet<string> prefixes)
        => MatchesSkillAnchorOrToken(rule.RuleId, normalizedSkillId, slug, prefixes)
           || (rule.KnotAnchors ?? []).Any(a => MatchesSkillAnchorOrToken(a, normalizedSkillId, slug, prefixes));

    public static bool MatchesSkillHead(CompiledDecisionHeadDto head, string normalizedSkillId, string slug, HashSet<string> prefixes, SoftwareBehaviorScript[] scripts)
    {
        if (MatchesSlug(head.Domain, slug) || MatchesSlug(head.HeadId, slug) || MatchesSlug(head.Domain, normalizedSkillId) || MatchesSlug(head.HeadId, normalizedSkillId))
        {
            return true;
        }
        foreach (var prefix in prefixes)
        {
            if ((!string.IsNullOrWhiteSpace(head.HeadId) && head.HeadId.StartsWith($"{prefix}:", StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(head.Domain) && head.Domain.StartsWith($"{prefix}.", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return !string.IsNullOrWhiteSpace(head.Domain) && scripts.Any(s => !string.IsNullOrWhiteSpace(s.Source) && s.Source.Contains(head.Domain, StringComparison.Ordinal));
    }

    public static void CollectScreenKeysFromExpertise(GiExportedZettel[] zettels, GiExportedRule[] rules, SortedSet<string> screenKeys)
    {
        foreach (var z in zettels)
        {
            TryExtractScreenToken(z.EnvironmentAnchor, screenKeys);
            TryExtractScreenToken(z.KnotId, screenKeys);
            foreach (var tied in z.TiedKnotIds ?? []) { TryExtractScreenToken(tied, screenKeys); }
        }
        foreach (var r in rules) { foreach (var anchor in r.KnotAnchors ?? []) { TryExtractScreenToken(anchor, screenKeys); } }
    }

    public static void DetectEntityContractsInSource(string? source, SortedSet<string> contracts)
    {
        if (string.IsNullOrWhiteSpace(source)) { return; }
        if (source.Contains("ISourceControlEntity", StringComparison.Ordinal)) { contracts.Add("entity.vcs"); }
        if (source.Contains("IRasterCanvasEntity", StringComparison.Ordinal)) { contracts.Add("entity.canvas.raster"); }
    }

    public static void DetectScreenAppKeysInText(string? text, SortedSet<string> screenKeys)
    {
        if (string.IsNullOrWhiteSpace(text)) { return; }
        foreach (Match match in ScreenAppKeyTokenRegex().Matches(text))
        {
            var key = match.Groups["key"].Value.Trim();
            if (!string.IsNullOrWhiteSpace(key)) { screenKeys.Add(key); }
        }
    }

    public static GiExportedExpertisePack EnsureScreenCompoundingExpertise(
        GiExportedExpertisePack expertise, string normalizedSkillId, string title, string summary,
        string[] screenAppKeys, SoftwareBehaviorScript[] scripts, SoftwareFeatureFile[] features)
    {
        var zettels = new List<GiExportedZettel>(expertise.Zettels ?? []);
        var rules = new List<GiExportedRule>(expertise.Rules ?? []);
        var skillAnchor = $"skill:{normalizedSkillId}";
        var hasSpecRef = scripts.Any(static s => s.Source.Contains("ComposedViewSpec", StringComparison.Ordinal))
            || features.Any(static f => f.Content.Contains("ComposedViewSpec", StringComparison.Ordinal));
        foreach (var screenKey in screenAppKeys)
        {
            var screenAnchor = $"screen:{screenKey}";
            var zettelId = $"zettel:screen:{SanitizeFilePart(screenKey)}";
            if (!zettels.Any(z => string.Equals(z.KnotId, zettelId, StringComparison.OrdinalIgnoreCase) || string.Equals(z.EnvironmentAnchor, screenAnchor, StringComparison.OrdinalIgnoreCase)))
            {
                zettels.Add(new(zettelId, $"{(hasSpecRef ? "ComposedViewSpec" : "DynamicScreen")} screen '{screenKey}' for {title}: {summary}",
                    IntoChat.Sdk.AI.Knowledge.KnotModality.StablePattern, screenAnchor, [skillAnchor, screenAnchor], 0.96f));
            }
            var ruleId = $"rule:screen:{SanitizeFilePart(screenKey)}";
            if (!rules.Any(r => string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase)))
            {
                rules.Add(new(ruleId, BuildScreenRoutingRuleExpression(screenKey, normalizedSkillId), 1,
                    [new("screenKey", screenKey), new("skillId", normalizedSkillId)], 0.98f, 1, [skillAnchor, screenAnchor]));
            }
        }
        return expertise with { Zettels = [.. zettels], Rules = [.. rules] };
    }

    public static bool IsForbiddenScreenKey(string? screenKey)
        => string.IsNullOrWhiteSpace(screenKey)
           || BuiltInSoftware.Roots.Contains(screenKey.Trim())
           || screenKey.Trim().StartsWith("settings", StringComparison.OrdinalIgnoreCase)
           || screenKey.Trim().StartsWith("app.", StringComparison.OrdinalIgnoreCase);

    public static string BuildScreenRoutingRuleExpression(string screenKey, string skillId)
        => $"screen == \"{screenKey}\" => skill:{skillId}";

    public static bool ValidateGherkinStructure(string? content, out string? error)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            error = "BDD feature content is empty.";
            return false;
        }
        if (!content.Contains("Feature:", StringComparison.OrdinalIgnoreCase))
        {
            error = "Missing 'Feature:' header.";
            return false;
        }
        if (CountGherkinScenarios(content) == 0)
        {
            error = "No 'Scenario:' or 'Scenario Outline:' block found.";
            return false;
        }
        error = null;
        return true;
    }

    internal static int CountGherkinScenarios(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) { return 0; }
        var count = 0;
        foreach (var raw in content.Split('\n'))
        {
            var line = raw.TrimStart();
            if (line.StartsWith("Scenario:", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Scenario Outline:", StringComparison.OrdinalIgnoreCase))
            {
                count++;
            }
        }
        return count;
    }

    public static string SanitizeFilePart(string raw)
    {
        var chars = raw.Trim().Select(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray();
        var clean = new string(chars).Trim('-');
        return string.IsNullOrWhiteSpace(clean) ? "skill" : clean;
    }

    public static string FormatTitleFromSlug(string slug)
        => string.Join(' ', slug.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(static part => char.ToUpperInvariant(part[0]) + part[1..]));

    private static void TryExtractScreenToken(string? token, SortedSet<string> target)
    {
        if (string.IsNullOrWhiteSpace(token)) { return; }
        var trimmed = token.Trim();
        if (trimmed.StartsWith("screen:", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 7) { target.Add(trimmed[7..].Trim()); }
        else if (trimmed.StartsWith("dynamic-screen:", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 15) { target.Add(trimmed[15..].Trim()); }
    }

    [GeneratedRegex(@"(?:screen\.dynamic:|screen:|ScreenAppKey\s*[:=]\s*""?|screen_compose\s*\(\s*""?)(?<key>[a-zA-Z0-9][a-zA-Z0-9._-]{1,63})", RegexOptions.CultureInvariant)]
    private static partial Regex ScreenAppKeyTokenRegex();
}
