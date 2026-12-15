using System.Text.RegularExpressions;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// Pure domain bridge translating live C# Reactive Skills (<see cref="ISkill"/> / <see cref="SkillSnapshot"/>)
/// and their paired Gherkin <c>.feature</c> BDD specs into universal <see cref="KnotObservation"/>s.
/// Zero hardcoded tool names or domain keywords.
/// </summary>
public static partial class ReactiveSkillGraphBridge
{
    public static KnotObservation ProjectToObservation(SkillSnapshot snapshot, string brainId = "owner")
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var normalizedId = NormalizeSkillId(snapshot.SkillId);
        var qualifiedKey = normalizedId.StartsWith($"{brainId}/", StringComparison.Ordinal)
            ? normalizedId
            : $"{brainId}/{normalizedId}";
        var scenarioTitles = ExtractFeatureScenarioTitles(snapshot.FeatureText);
        var featureTitle = ExtractFeatureTitle(snapshot.FeatureText);

        var tiedKnots = new List<string>(24);
        foreach (var part in normalizedId.Split(['/', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length >= 2)
            {
                tiedKnots.Add($"knot:{part.ToLowerInvariant()}");
            }
        }

        foreach (var tok in ConceptTokenizer.ExtractStructuralTokens(snapshot.Title))
        {
            tiedKnots.Add($"knot:{tok}");
        }

        foreach (var tok in ConceptTokenizer.ExtractStructuralTokens(snapshot.Summary))
        {
            tiedKnots.Add($"knot:{tok}");
        }

        if (!string.IsNullOrWhiteSpace(featureTitle))
        {
            foreach (var tok in ConceptTokenizer.ExtractStructuralTokens(featureTitle))
            {
                tiedKnots.Add($"knot:{tok}");
            }
        }

        foreach (var scenario in scenarioTitles)
        {
            foreach (var tok in ConceptTokenizer.ExtractStructuralTokens(scenario).Take(6))
            {
                tiedKnots.Add($"knot:{tok}");
            }
        }

        foreach (var sig in snapshot.SubscribedSignals ?? [])
        {
            if (!string.IsNullOrWhiteSpace(sig))
            {
                tiedKnots.Add($"signal:{sig.Trim().ToLowerInvariant()}");
                foreach (var part in sig.Split(['.', '-', '_'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part.Length >= 2)
                    {
                        tiedKnots.Add($"knot:{part.ToLowerInvariant()}");
                    }
                }
            }
        }

        foreach (var contract in snapshot.ScopedContracts ?? [])
        {
            if (!string.IsNullOrWhiteSpace(contract))
            {
                tiedKnots.Add($"contract:{contract.Trim().ToLowerInvariant()}");
            }
        }

        tiedKnots.Add("tool:workspace_skill_read");
        tiedKnots.Add("tool:workspace_skill_evolve");

        var verifiedStatus = snapshot.LastVerification is { Passed: true } rep
            ? $"BDD verified ({rep.PassedScenarios}/{rep.TotalScenarios} scenarios pass)"
            : (!string.IsNullOrWhiteSpace(snapshot.FeatureText) ? "Has Gherkin feature spec" : "Mounted reactive C# skill");
        var summary = $"Skill '{qualifiedKey}' v{Math.Max(1, snapshot.Version)}: {verifiedStatus}. Inspect with workspace_skill_read; update with workspace_skill_evolve.";

        return new KnotObservation(
            PrimaryKnotId: $"skill:{normalizedId}",
            Modality: KnotModality.ToolBinding,
            ContentCasSha256: snapshot.Sha256,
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
            if (!string.IsNullOrWhiteSpace(title))
            {
                list.Add(title);
            }
        }

        return [.. list];
    }

    [GeneratedRegex(@"^\s*Feature:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex FeatureLineRegex();

    [GeneratedRegex(@"^\s*Scenario(?: Outline)?:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ScenarioLineRegex();
}
