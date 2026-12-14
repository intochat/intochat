using System.Text.RegularExpressions;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// Pure DDD domain service translating live C# Reactive Skills (<see cref="ISkill"/> / <see cref="SkillSnapshot"/>)
/// and their paired Gherkin <c>.feature</c> BDD specifications into resonant <see cref="EngineeringPlaybook"/>s,
/// Graph B <c>skill:*</c> / <c>signal:*</c> / <c>concept:*</c> nodes, and ordered <c>skill_read</c> / <c>skill_evolve</c> recipes.
/// </summary>
public static partial class ReactiveSkillGraphBridge
{
    public static EngineeringPlaybook ProjectToPlaybook(SkillSnapshot snapshot, string brainId = "owner")
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var normalizedId = NormalizeSkillId(snapshot.SkillId);
        var qualifiedKey = normalizedId.StartsWith($"{brainId}/", StringComparison.Ordinal)
            ? normalizedId
            : $"{brainId}/{normalizedId}";
        var scenarioTitles = ExtractFeatureScenarioTitles(snapshot.FeatureText);
        var featureTitle = ExtractFeatureTitle(snapshot.FeatureText);

        var triggers = new List<string>(24);
        foreach (var part in normalizedId.Split(['/', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length >= 2)
            {
                triggers.Add(part.ToLowerInvariant());
            }
        }

        foreach (var kw in ConceptTokenizer.ExtractKeywords(snapshot.Title))
        {
            triggers.Add(kw);
        }

        foreach (var kw in ConceptTokenizer.ExtractKeywords(snapshot.Summary))
        {
            triggers.Add(kw);
        }

        if (!string.IsNullOrWhiteSpace(featureTitle))
        {
            foreach (var kw in ConceptTokenizer.ExtractKeywords(featureTitle))
            {
                triggers.Add(kw);
            }
        }

        foreach (var scenario in scenarioTitles)
        {
            foreach (var kw in ConceptTokenizer.ExtractKeywords(scenario).Take(6))
            {
                triggers.Add(kw);
            }
        }

        foreach (var sig in snapshot.SubscribedSignals ?? [])
        {
            foreach (var part in sig.Split(['.', '-', '_'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.Length >= 2)
                {
                    triggers.Add(part.ToLowerInvariant());
                }
            }
        }

        if (normalizedId.Contains("pr", StringComparison.OrdinalIgnoreCase)
            || triggers.Any(static t => t.StartsWith("pull", StringComparison.OrdinalIgnoreCase)
                                     || t.StartsWith("review", StringComparison.OrdinalIgnoreCase)))
        {
            triggers.InsertRange(0, ["pr", "pull", "request", "review", "reviewer", "diff"]);
        }

        triggers.AddRange(["skill", "feature", "bdd"]);

        var distinctTriggers = triggers
            .Where(static t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(28)
            .ToArray();

        var tools = new List<string> { "workspace_skill_read" };
        if ((snapshot.ScopedContracts ?? []).Any(static c => c.Contains("Roslyn", StringComparison.OrdinalIgnoreCase)))
        {
            tools.Add("ino_workbench_roslyn_diagnostics");
        }

        if ((snapshot.ScopedContracts ?? []).Any(static c => c.Contains("GitHub", StringComparison.OrdinalIgnoreCase)))
        {
            tools.Add("github_pull_request_state");
        }

        tools.Add("workspace_skill_evolve");

        var verifiedBadge = snapshot.LastVerification is { Passed: true } rep
            ? $"BDD Verified ({rep.PassedScenarios}/{rep.TotalScenarios} Gherkin scenarios green)"
            : (!string.IsNullOrWhiteSpace(snapshot.FeatureText) ? "Has Gherkin .feature spec" : "Live mounted C# behavior script");
        var mountState = snapshot.IsMounted ? "Mounted & active on IBehaviorHost" : "Registered in ISkill";
        var signalSummary = snapshot.SubscribedSignals is { Length: > 0 } sigs
            ? $"Reacts to signals: {string.Join(", ", sigs)}"
            : "On-demand / reactive C# skill";
        var scenarioSummary = scenarioTitles.Length > 0
            ? $"Gherkin .feature scenarios: {string.Join(" | ", scenarioTitles)}"
            : "Always evolve C# source together with its paired Gherkin .feature BDD specification via skill_evolve.";

        var title = string.IsNullOrWhiteSpace(snapshot.Title) || string.Equals(snapshot.Title, normalizedId, StringComparison.OrdinalIgnoreCase)
            ? (!string.IsNullOrWhiteSpace(featureTitle) ? $"C# Reactive Skill '{normalizedId}': {featureTitle}" : $"C# Reactive Skill '{normalizedId}'")
            : $"C# Reactive Skill '{normalizedId}': {snapshot.Title}";

        return new EngineeringPlaybook(
            PlaybookId: $"playbook:skill:{normalizedId}",
            Title: title,
            TriggerConcepts: distinctTriggers,
            OrderedToolRecipe: [.. tools.Distinct(StringComparer.Ordinal)],
            TargetFilesAndArtifacts:
            [
                $"workspace.skill/{normalizedId}",
                $"{normalizedId}.cs",
                $"{normalizedId}.feature",
            ],
            StandingConstraints:
            [
                $"{mountState} (v{Math.Max(1, snapshot.Version)}, {verifiedBadge}). Inspect via workspace_skill_read(key='{qualifiedKey}') before duplicating logic.",
                signalSummary,
                scenarioSummary,
                $"When updating or extending this skill, call workspace_skill_evolve(key='{qualifiedKey}', ...) with BOTH updated CSharpSource and Gherkin FeatureText so InMemoryFeatureRunner verifies every scenario on TestOS before hot-mounting.",
            ],
            QualityScore: snapshot.IsMounted ? 1.22f : 1.08f);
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
            UpdatedAt: manifest.MountedAt);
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

        var matches = ScenarioLineRegex().Matches(featureText);
        var list = new List<string>(matches.Count);
        foreach (Match m in matches)
        {
            var title = m.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(title))
            {
                list.Add(title);
            }
        }

        return [.. list];
    }

    public static string NormalizeSkillId(string skillId)
        => string.IsNullOrWhiteSpace(skillId) ? "unnamed-skill" : skillId.Trim().Trim('/');

    [GeneratedRegex(@"^\s*Feature:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex FeatureLineRegex();

    [GeneratedRegex(@"^\s*Scenario(?:\s+Outline)?:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex ScenarioLineRegex();
}
