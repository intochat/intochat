using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.Apps;

internal static class SkillCliCsrExporter
{
    public static async Task<GiExportedExpertisePack?> ExportScopedExpertiseAsync(
        string? homePath, string brainId, string normalizedSkillId, string slug, string? masterKeyBase64, bool isShippedNull, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(homePath) && !isShippedNull) { return null; }
        var cfgDict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(homePath)) { cfgDict[IntoChatOSNames.HomeKey] = homePath; }
        var home = SovereignHome.Resolve(new ConfigurationBuilder().AddInMemoryCollection(cfgDict).Build());
        if (!File.Exists(home.BrainGraphBCsrPath(brainId))) { return null; }
        IMasterKeyCustody? custody = !string.IsNullOrWhiteSpace(masterKeyBase64) ? new ConfiguredMasterKeyCustody(Convert.FromBase64String(masterKeyBase64)) : null;
        var coordinator = new BrainResonanceCoordinator(csrStore: new SovereignGraphBCsrStore(home, custody));
        var brain = new BrainId(brainId);
        await coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        var fullPack = BuildSanitizedPack(coordinator, brain);
        return ScopePack(fullPack, normalizedSkillId, slug, isShippedNull);
    }

    public static GiExportedExpertisePack? MergeExpertise(GiExportedExpertisePack? basePack, GiExportedExpertisePack? extraPack, string sourceTag)
    {
        if (extraPack is null) { return basePack; }
        var zettels = new Dictionary<string, GiExportedZettel>(StringComparer.Ordinal);
        foreach (var z in basePack?.Zettels ?? []) { zettels[z.KnotId] = z; }
        foreach (var z in extraPack.Zettels ?? []) { zettels[z.KnotId] = z; }
        var rules = new Dictionary<string, GiExportedRule>(StringComparer.Ordinal);
        foreach (var r in basePack?.Rules ?? []) { rules[r.RuleId] = r; }
        foreach (var r in extraPack.Rules ?? []) { rules[r.RuleId] = r; }
        return new(sourceTag, Math.Max(basePack?.ExportedAtUnixMs ?? 0L, extraPack.ExportedAtUnixMs), [.. zettels.Values], [.. rules.Values]);
    }

    private static GiExportedExpertisePack BuildSanitizedPack(BrainResonanceCoordinator coordinator, BrainId brain)
    {
        var zettels = coordinator.GetRegisteredZettels(brain)
            .Where(static z => z.QualityScore >= 0.90f && !ContainsPrivateLeak(z.Summary))
            .Select(SanitizeZettel).ToArray();
        var bundle = coordinator.ExportPromotedSkillBundle(brain);
        var rules = bundle.Rules
            .Where(static r => r.Rule.VerificationScore >= BrainResonanceCoordinator.DefaultGateMinVerificationScore && !ContainsPrivateLeak(r.Rule.CSharpExpressionSource))
            .Select(static r => new GiExportedRule(r.Rule.RuleId, r.Rule.CSharpExpressionSource, (int)Math.Max(1, Math.Round(r.Rule.Score)),
                r.Rule.ContextBindings is null ? [] : [.. r.Rule.ContextBindings.Select(static kv => new GiExportedRuleBinding(kv.Key, kv.Value))],
                r.Rule.VerificationScore, r.Rule.HierarchyLevel, r.KnotAnchors)).ToArray();
        return new("general-expertise", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), zettels, rules);
    }

    private static GiExportedExpertisePack? ScopePack(GiExportedExpertisePack fullPack, string normalizedSkillId, string slug, bool fallbackTop)
    {
        var prefixes = BuildSlugPrefixes(slug);
        var scopedZettels = (fullPack.Zettels ?? []).Where(z => MatchesPrefix(z.KnotId, z.EnvironmentAnchor, prefixes)).ToArray();
        var scopedRules = (fullPack.Rules ?? []).Where(r => MatchesRulePrefix(r, prefixes)).ToArray();
        if (fallbackTop && scopedZettels.Length == 0 && scopedRules.Length == 0)
        {
            scopedZettels = [.. (fullPack.Zettels ?? []).Take(64)];
            scopedRules = [.. (fullPack.Rules ?? []).Take(32)];
        }
        return scopedZettels.Length > 0 || scopedRules.Length > 0
            ? new(normalizedSkillId, fullPack.ExportedAtUnixMs, scopedZettels, scopedRules) : null;
    }

    private static GiExportedZettel SanitizeZettel(ZettelKnotRecord z)
    {
        var summary = z.Summary.Trim();
        var extra = ExtractTokens($"{z.KnotId} {summary}").Take(10).Select(static t => $"knot:{t}");
        var ties = z.TiedKnotIds.Where(static t => !t.StartsWith("ctx:", StringComparison.Ordinal) && !ContainsAbsPath(t))
            .Concat(extra).Distinct(StringComparer.Ordinal).ToArray();
        var anchor = string.IsNullOrWhiteSpace(z.EnvironmentAnchor) || z.EnvironmentAnchor.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase) || ContainsAbsPath(z.EnvironmentAnchor)
            ? "experience/shared" : z.EnvironmentAnchor.Trim();
        return new(z.KnotId, summary, z.Modality, anchor, ties, z.QualityScore);
    }

    private static string[] ExtractTokens(string text)
        => [.. text.ToLowerInvariant().Split([' ', '\t', '\r', '\n', ':', '/', '.', ',', ';', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(static t => t.Length >= 3).Distinct(StringComparer.Ordinal)];

    private static bool ContainsPrivateLeak(string? text)
        => !string.IsNullOrWhiteSpace(text) && (text.Contains("C:\\Users\\", StringComparison.OrdinalIgnoreCase)
            || text.Contains("/Users/", StringComparison.OrdinalIgnoreCase) || text.Contains("User: ", StringComparison.Ordinal) || text.Contains("Reply: ", StringComparison.Ordinal));

    private static bool ContainsAbsPath(string token)
        => token.Contains(":\\", StringComparison.Ordinal) || token.Contains(":/", StringComparison.Ordinal)
           || token.StartsWith("/Users/", StringComparison.OrdinalIgnoreCase) || token.StartsWith("/home/", StringComparison.OrdinalIgnoreCase);

    private static string[] BuildSlugPrefixes(string slug)
        => [.. new[] { slug }.Concat(slug.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static p => p.Length >= 3)).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static bool MatchesPrefix(string knotId, string anchor, string[] prefixes)
        => prefixes.Any(p => knotId.Contains(p, StringComparison.OrdinalIgnoreCase) || anchor.Contains(p, StringComparison.OrdinalIgnoreCase));

    private static bool MatchesRulePrefix(GiExportedRule rule, string[] prefixes)
        => prefixes.Any(p => rule.RuleId.Contains(p, StringComparison.OrdinalIgnoreCase) || (rule.KnotAnchors ?? []).Any(a => a.Contains(p, StringComparison.OrdinalIgnoreCase)));
}
