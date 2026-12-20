using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

public static partial class ReactiveSkillGraphBridge
{
    public static string ComputeCanonicalDigest(SkillSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var basis = !string.IsNullOrWhiteSpace(snapshot.Sha256)
            ? $"{snapshot.Sha256}|{snapshot.IsMounted}|{snapshot.FeatureText?.Length ?? 0}|{snapshot.Version}"
            : $"{snapshot.CSharpSource}|{snapshot.FeatureText}|{snapshot.IsMounted}|{snapshot.Version}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(basis)));
    }

    public static KnotObservation ProjectToObservation(SkillSnapshot snapshot, string brainId = "owner")
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var normalizedId = NormalizeSkillId(snapshot.SkillId);
        var qualifiedKey = normalizedId.StartsWith($"{brainId}/", StringComparison.Ordinal) ? normalizedId : $"{brainId}/{normalizedId}";
        var tiedKnots = CollectTiedKnots(snapshot, normalizedId);
        var verifiedStatus = snapshot.LastVerification is { Passed: true } rep
            ? $"BDD verified ({rep.PassedScenarios}/{rep.TotalScenarios} scenarios pass)"
            : (!string.IsNullOrWhiteSpace(snapshot.FeatureText) ? "Has Gherkin feature spec" : "Mounted reactive C# skill");
        var summary = $"Skill '{qualifiedKey}' v{Math.Max(1, snapshot.Version)}: {verifiedStatus}. Inspect with workspace_skill_read; update with workspace_skill_evolve.";
        var digest = ComputeCanonicalDigest(snapshot);

        return new KnotObservation(
            PrimaryKnotId: $"skill:{normalizedId}",
            Modality: KnotModality.ToolBinding,
            ContentCasSha256: digest,
            EnvironmentAnchor: $"workspace.skill/{qualifiedKey}",
            TiedKnotIds: [.. tiedKnots.Where(static t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal).Take(32)],
            Embedding: null,
            OutcomeScore: snapshot.IsMounted ? 1.20f : 1.05f,
            Summary: summary);
    }

    public static SkillSnapshot ProjectManifestFallback(BehaviorScriptManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return new SkillSnapshot(
            SkillId: NormalizeSkillId(manifest.ScriptId),
            Title: manifest.ScriptId,
            Summary: $"Mounted C# reactive behavior script ({manifest.ExperienceId ?? "custom"}).",
            Version: 1,
            CSharpSource: manifest.CSharpSource ?? string.Empty,
            FeatureText: string.Empty,
            Sha256: manifest.Sha256,
            IsMounted: manifest.Status == BehaviorMountStatus.Running || manifest.Status == BehaviorMountStatus.Mounted,
            SubscribedSignals: manifest.SubscribedSignals ?? [],
            ScopedContracts: manifest.ScopedContracts ?? [],
            ConsentedContracts: manifest.ScopedContracts ?? [],
            LastVerification: null,
            PendingRevision: null,
            UpdatedAt: null);
    }

    public static string NormalizeSkillId(string? skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return "unnamed-skill";
        }

        var trimmed = skillId.Trim().Trim('/');
        if (trimmed.StartsWith("skill:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["skill:".Length..];
        }

        return trimmed.ToLowerInvariant();
    }

    public static string? ExtractFeatureTitle(string? featureText)
    {
        if (string.IsNullOrWhiteSpace(featureText))
        {
            return null;
        }

        var match = FeatureLineRegex().Match(featureText);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    public static string[] ExtractFeatureScenarioTitles(string? featureText)
    {
        if (string.IsNullOrWhiteSpace(featureText))
        {
            return [];
        }

        var list = new List<string>();
        foreach (Match m in ScenarioLineRegex().Matches(featureText))
        {
            var title = m.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(title)) { list.Add(title); }
        }

        return [.. list];
    }

    private static List<string> CollectTiedKnots(SkillSnapshot snapshot, string normalizedId)
    {
        var tiedKnots = new List<string>(24);
        AddSplitTokens(tiedKnots, normalizedId, ['/', '-', '_', '.']);
        AddStructuralKnots(tiedKnots, snapshot.Title);
        AddStructuralKnots(tiedKnots, snapshot.Summary);
        AddStructuralKnots(tiedKnots, ExtractFeatureTitle(snapshot.FeatureText));

        foreach (var scenario in ExtractFeatureScenarioTitles(snapshot.FeatureText))
        {
            foreach (var tok in ConceptTokenizer.ExtractStructuralTokens(scenario).Take(6)) { tiedKnots.Add($"knot:{tok}"); }
        }

        AddSignalAndContractKnots(tiedKnots, snapshot);
        tiedKnots.Add("tool:workspace_skill_read");
        tiedKnots.Add("tool:workspace_skill_evolve");
        return tiedKnots;
    }

    private static void AddSignalAndContractKnots(List<string> tiedKnots, SkillSnapshot snapshot)
    {
        foreach (var sig in snapshot.SubscribedSignals ?? [])
        {
            if (string.IsNullOrWhiteSpace(sig)) { continue; }
            tiedKnots.Add($"signal:{sig.Trim().ToLowerInvariant()}");
            AddSplitTokens(tiedKnots, sig, ['.', '-', '_']);
        }

        foreach (var contract in snapshot.ScopedContracts ?? [])
        {
            if (!string.IsNullOrWhiteSpace(contract)) { tiedKnots.Add($"contract:{contract.Trim().ToLowerInvariant()}"); }
        }
    }

    private static void AddStructuralKnots(List<string> tiedKnots, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) { return; }
        foreach (var tok in ConceptTokenizer.ExtractStructuralTokens(text)) { tiedKnots.Add($"knot:{tok}"); }
    }

    private static void AddSplitTokens(List<string> tiedKnots, string text, char[] separators)
    {
        foreach (var part in text.Split(separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length >= 2) { tiedKnots.Add($"knot:{part.ToLowerInvariant()}"); }
        }
    }

    [GeneratedRegex(@"^\s*Feature:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex FeatureLineRegex();

    [GeneratedRegex(@"^\s*Scenario(?: Outline)?:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ScenarioLineRegex();
}
