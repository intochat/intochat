using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

internal sealed partial class SkillPackagerNeuron
{
    private async Task<(
        ExperienceBehaviorScript[] Scripts,
        ExperienceFeatureFile[] Features,
        string Title,
        string Summary,
        string[] RequiredEntities,
        string[] ScreenAppKeys)> CollectScriptsAndFeaturesAsync(
        string normalizedSkillId,
        string slug,
        CancellationToken ct)
    {
        var scripts = new List<ExperienceBehaviorScript>();
        var features = new List<ExperienceFeatureFile>();
        var contracts = new SortedSet<string>(StringComparer.Ordinal);
        var screenKeys = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        string? title = null;
        string? summary = null;

        if (Context.ClassOf("behavior.host") is not null)
        {
            var host = Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
            var mounted = await host.ListMounted(ct).ConfigureAwait(true);
            foreach (var item in mounted)
            {
                var matchesExperience = string.Equals(item.ExperienceId, normalizedSkillId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.ExperienceId, $"skill:{normalizedSkillId}", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.ExperienceId, slug, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.ExperienceId, $"skill:{slug}", StringComparison.OrdinalIgnoreCase);

                if (!matchesExperience && !MatchesSlug(item.ScriptId, slug))
                {
                    continue;
                }

                var src = item.CSharpSource ?? string.Empty;
                scripts.Add(new ExperienceBehaviorScript(item.ScriptId, src, BehaviorScriptCompilation.ComputeSha256(src)));
                foreach (var c in item.ScopedContracts ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(c))
                    {
                        contracts.Add(c.Trim());
                    }
                }
            }
        }

        if (Context.ClassOf("workspace.skill") is not null)
        {
            var candidateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { slug, normalizedSkillId };
            foreach (var s in scripts)
            {
                candidateIds.Add(s.ScriptId);
            }

            foreach (var cid in candidateIds)
            {
                try
                {
                    var skill = Brain.Get<ISkill>(IScriptCursor.Name(cid));
                    var snap = await skill.Read(ct).ConfigureAwait(true);
                    if (string.IsNullOrWhiteSpace(snap.CSharpSource) && string.IsNullOrWhiteSpace(snap.FeatureText))
                    {
                        continue;
                    }

                    title ??= string.IsNullOrWhiteSpace(snap.Title) ? null : snap.Title.Trim();
                    summary ??= string.IsNullOrWhiteSpace(snap.Summary) ? null : snap.Summary.Trim();

                    if (!string.IsNullOrWhiteSpace(snap.CSharpSource))
                    {
                        var resolvedId = string.IsNullOrWhiteSpace(snap.SkillId) ? cid : snap.SkillId;
                        var snapSha = BehaviorScriptCompilation.ComputeSha256(snap.CSharpSource);
                        if (scripts.All(x => !string.Equals(x.ScriptId, resolvedId, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(x.Sha256, snapSha, StringComparison.OrdinalIgnoreCase)))
                        {
                            scripts.Add(new ExperienceBehaviorScript(resolvedId, snap.CSharpSource, snapSha));
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(snap.FeatureText))
                    {
                        var featurePath = $"{SanitizeFilePart(cid)}.feature";
                        var trimmedFeature = snap.FeatureText.Trim();
                        if (features.All(f => !string.Equals(f.Path, featurePath, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals((f.Content ?? string.Empty).Trim(), trimmedFeature, StringComparison.Ordinal)))
                        {
                            features.Add(new ExperienceFeatureFile(featurePath, snap.FeatureText));
                        }
                    }

                    foreach (var c in snap.ScopedContracts ?? [])
                    {
                        if (!string.IsNullOrWhiteSpace(c))
                        {
                            contracts.Add(c.Trim());
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log_Optional_skill_read_skipped(_logger, ex, cid);
                }
            }
        }

        // Normalize detected [EntityContract] tokens and screen app keys from script source & BDD features
        foreach (var script in scripts)
        {
            DetectEntityContractsInSource(script.Source, contracts);
            DetectScreenAppKeysInText(script.Source, screenKeys);
        }

        foreach (var feature in features)
        {
            DetectScreenAppKeysInText(feature.Content, screenKeys);
        }

        // Collect declared ScreenAppKeys from IInstallationStore if this skill is already installed with screens
        var store = ResolveInstallationStore();
        if (store is not null)
        {
            try
            {
                var capRef = CapabilityRef.Parse(SkillIdentityMigration.NormalizeId(normalizedSkillId));
                var install = await store.Read(capRef, ct).ConfigureAwait(true);
                foreach (var key in install?.Requirements?.ScreenAppKeys ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        screenKeys.Add(key.Trim());
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log_Optional_skill_read_skipped(_logger, ex, normalizedSkillId);
            }
        }

        var resolvedTitle = title ?? FormatTitleFromSlug(slug);
        var resolvedSummary = summary ?? $"Portable GI mini-graph skill bundle for '{normalizedSkillId}'.";
        return ([.. scripts], [.. features], resolvedTitle, resolvedSummary, [.. contracts], [.. screenKeys]);
    }

    private ICapabilityCas ResolveCas()
        => cas
            ?? services?.GetService<ICapabilityCas>()
            ?? new BrainCasStoreAdapter(services?.GetService<IBrainCasStore>());

    private IInstallationStore? ResolveInstallationStore()
    {
        if (Context.ClassOf("apps.installations") is not null)
        {
            return Brain.Get<IInstallationStore>(new NeuronId(Id.Brain, "apps.installations", "main"));
        }

        return services?.GetService<IInstallationStore>();
    }

    private static bool IsForbiddenScreenKey(string? key)
        => !string.IsNullOrWhiteSpace(key)
            && key.Contains("pin-vault", StringComparison.OrdinalIgnoreCase);

    private static void DetectScreenAppKeysInText(string? text, SortedSet<string> screenKeys)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        foreach (Match match in ScreenAppKeyTokenRegex().Matches(text))
        {
            var key = match.Groups["key"].Value.Trim();
            if (!string.IsNullOrWhiteSpace(key))
            {
                screenKeys.Add(key);
            }
        }
    }

    private static void CollectScreenKeysFromExpertise(
        GiExportedZettel[] zettels,
        GiExportedRule[] rules,
        SortedSet<string> screenKeys)
    {
        static void TryExtract(string? token, SortedSet<string> target)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return;
            }

            var trimmed = token.Trim();
            if (trimmed.StartsWith("screen:", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 7)
            {
                target.Add(trimmed[7..].Trim());
            }
            else if (trimmed.StartsWith("dynamic-screen:", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 15)
            {
                target.Add(trimmed[15..].Trim());
            }
        }

        foreach (var z in zettels)
        {
            TryExtract(z.EnvironmentAnchor, screenKeys);
            TryExtract(z.KnotId, screenKeys);
            foreach (var tied in z.TiedKnotIds ?? [])
            {
                TryExtract(tied, screenKeys);
            }
        }

        foreach (var r in rules)
        {
            foreach (var anchor in r.KnotAnchors ?? [])
            {
                TryExtract(anchor, screenKeys);
            }
        }
    }

    private static GiExportedExpertisePack EnsureScreenCompoundingExpertise(
        GiExportedExpertisePack expertise,
        string normalizedSkillId,
        string title,
        string summary,
        string[] screenAppKeys,
        ExperienceBehaviorScript[] scripts,
        ExperienceFeatureFile[] features)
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
            if (!zettels.Any(z => string.Equals(z.KnotId, zettelId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(z.EnvironmentAnchor, screenAnchor, StringComparison.OrdinalIgnoreCase)))
            {
                var specTag = hasSpecRef ? "ComposedViewSpec" : "DynamicScreen";
                zettels.Add(new GiExportedZettel(
                    KnotId: zettelId,
                    Summary: $"{specTag} screen '{screenKey}' for {title}: {summary}",
                    Modality: KnotModality.StablePattern,
                    EnvironmentAnchor: screenAnchor,
                    TiedKnotIds: [skillAnchor, screenAnchor],
                    QualityScore: 0.96f));
            }

            var ruleId = $"rule:screen:{SanitizeFilePart(screenKey)}";
            if (!rules.Any(r => string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase)))
            {
                var ruleExpr = BuildScreenRoutingRuleExpression(screenKey, normalizedSkillId);
                rules.Add(new GiExportedRule(
                    RuleId: ruleId,
                    CSharpExpressionSource: ruleExpr,
                    SupportCount: 1,
                    ContextBindings:
                    [
                        new GiExportedRuleBinding("screenKey", screenKey),
                        new GiExportedRuleBinding("skillId", normalizedSkillId),
                    ],
                    VerificationScore: 0.98f,
                    HierarchyLevel: 1,
                    KnotAnchors: [skillAnchor, screenAnchor]));
            }
        }

        return expertise with
        {
            Zettels = [.. zettels],
            Rules = [.. rules],
        };
    }

    internal static string BuildScreenRoutingRuleExpression(string screenKey, string skillId)
        => string.Join('\n',
        [
            "// Turn-2+ zero-token screen routing rule (5-10 lines)",
            $"var targetScreen = \"{screenKey}\";",
            $"var skillAnchor = \"skill:{skillId}\";",
            "if (string.IsNullOrWhiteSpace(targetScreen))",
            "    return false;",
            "return !string.Equals(targetScreen, \"pin-vault\", StringComparison.OrdinalIgnoreCase)",
            "    && !string.IsNullOrWhiteSpace(skillAnchor);",
        ]);

    private static (string NormalizedId, string Publisher, string Slug) NormalizeSkillIdentity(string rawSkillId, string defaultPublisher)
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

    private static bool MatchesSlug(string? value, string slug)
        => !string.IsNullOrWhiteSpace(value)
            && (string.Equals(value.Trim(), slug, StringComparison.OrdinalIgnoreCase)
                || value.Contains(slug, StringComparison.OrdinalIgnoreCase));

    private static HashSet<string> CollectSkillPrefixes(string slug, ExperienceBehaviorScript[] scripts)
    {
        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { slug };
        foreach (var part in slug.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length >= 6)
            {
                prefixes.Add(part);
            }
        }

        foreach (var s in scripts)
        {
            if (!string.IsNullOrWhiteSpace(s.ScriptId))
            {
                var slash = s.ScriptId.IndexOf('/', StringComparison.Ordinal);
                if (slash > 0)
                {
                    prefixes.Add(s.ScriptId[..slash].Trim());
                }
            }
        }

        return prefixes;
    }

    private static bool MatchesSkillAnchorOrToken(string? value, string normalizedSkillId, string slug, HashSet<string> prefixes)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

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
            if (v.StartsWith($"zettel:{prefix}-", StringComparison.OrdinalIgnoreCase)
                || v.StartsWith($"zettel:{prefix}:", StringComparison.OrdinalIgnoreCase)
                || v.StartsWith($"{prefix}-", StringComparison.OrdinalIgnoreCase)
                || v.StartsWith($"{prefix}:", StringComparison.OrdinalIgnoreCase)
                || v.StartsWith($"rule:{prefix}-", StringComparison.OrdinalIgnoreCase)
                || v.StartsWith($"skill:{prefix}", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesSkillZettel(GiExportedZettel zettel, string normalizedSkillId, string slug, HashSet<string> prefixes)
        => MatchesSkillAnchorOrToken(zettel.EnvironmentAnchor, normalizedSkillId, slug, prefixes)
            || MatchesSkillAnchorOrToken(zettel.KnotId, normalizedSkillId, slug, prefixes)
            || (zettel.TiedKnotIds ?? []).Any(t =>
                !string.IsNullOrWhiteSpace(t)
                && t.StartsWith("skill:", StringComparison.OrdinalIgnoreCase)
                && MatchesSkillAnchorOrToken(t, normalizedSkillId, slug, prefixes));

    private static bool MatchesSkillRule(GiExportedRule rule, string normalizedSkillId, string slug, HashSet<string> prefixes)
        => MatchesSkillAnchorOrToken(rule.RuleId, normalizedSkillId, slug, prefixes)
            || (rule.KnotAnchors ?? []).Any(a => MatchesSkillAnchorOrToken(a, normalizedSkillId, slug, prefixes));

    private static bool MatchesSkillHead(
        CompiledDecisionHeadDto head,
        string normalizedSkillId,
        string slug,
        HashSet<string> prefixes,
        ExperienceBehaviorScript[] scripts)
    {
        if (MatchesSlug(head.Domain, slug)
            || MatchesSlug(head.HeadId, slug)
            || MatchesSlug(head.Domain, normalizedSkillId)
            || MatchesSlug(head.HeadId, normalizedSkillId))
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

        if (!string.IsNullOrWhiteSpace(head.Domain))
        {
            foreach (var script in scripts)
            {
                if (!string.IsNullOrWhiteSpace(script.Source)
                    && script.Source.Contains(head.Domain, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static ExperienceBehaviorScript? MatchScriptForFeature(ExperienceBehaviorScript[] scripts, string featurePath)
    {
        if (scripts.Length == 0)
        {
            return null;
        }

        var name = Path.GetFileNameWithoutExtension(featurePath);
        return scripts.FirstOrDefault(s =>
                s.ScriptId.Contains(name, StringComparison.OrdinalIgnoreCase)
                || name.Contains(s.ScriptId, StringComparison.OrdinalIgnoreCase))
            ?? scripts[0];
    }

    private static void DetectEntityContractsInSource(string? source, SortedSet<string> contracts)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return;
        }

        if (source.Contains("IDocumentationEntity", StringComparison.Ordinal))
        {
            contracts.Add("entity.docs.official");
        }

        if (source.Contains("ISourceControlEntity", StringComparison.Ordinal))
        {
            contracts.Add("entity.vcs");
        }

        if (source.Contains("IRasterCanvasEntity", StringComparison.Ordinal))
        {
            contracts.Add("entity.canvas.raster");
        }
    }

    internal static int CountGherkinScenarios(string? content)
        => string.IsNullOrWhiteSpace(content) ? 0 : ScenarioHeaderRegex().Matches(content).Count;

    internal static bool ValidateGherkinStructure(string? content, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(content))
        {
            error = "Feature content is empty.";
            return false;
        }

        if (!FeatureHeaderRegex().IsMatch(content))
        {
            error = "Missing 'Feature:' header.";
            return false;
        }

        if (!ScenarioHeaderRegex().IsMatch(content))
        {
            error = "Missing 'Scenario:' block.";
            return false;
        }

        if (!StepKeywordRegex().IsMatch(content))
        {
            error = "Scenario has no Given/When/Then steps.";
            return false;
        }

        return true;
    }

    private static string SanitizeFilePart(string raw)
    {
        var chars = raw.Trim().Select(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray();
        var clean = new string(chars).Trim('-');
        return string.IsNullOrWhiteSpace(clean) ? "skill" : clean;
    }

    private static string FormatTitleFromSlug(string slug)
        => string.Join(' ', slug.Split(['-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(static part => char.ToUpperInvariant(part[0]) + part[1..]));

    [GeneratedRegex(@"(?m)^\s*Feature\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex FeatureHeaderRegex();

    [GeneratedRegex(@"(?m)^\s*Scenario(?:\s+Outline)?\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex ScenarioHeaderRegex();

    [GeneratedRegex(@"(?m)^\s*(?:Given|When|Then|And|But)\s+\S", RegexOptions.CultureInvariant)]
    private static partial Regex StepKeywordRegex();

    [GeneratedRegex(@"(?:screen\.dynamic:|screen:|ScreenAppKey\s*[:=]\s*""?|screen_compose\s*\(\s*""?)(?<key>[a-zA-Z0-9][a-zA-Z0-9._-]{1,63})", RegexOptions.CultureInvariant)]
    private static partial Regex ScreenAppKeyTokenRegex();

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional ISkill read skipped for '{SkillId}'.")]
    private static partial void Log_Optional_skill_read_skipped(ILogger logger, Exception ex, string skillId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional ITrainingGym scorecard read skipped during skill packaging.")]
    private static partial void Log_Training_gym_read_skipped(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional behavior script compiler unavailable in minimal host for '{ScriptId}'.")]
    private static partial void Log_Optional_compiler_fallback(ILogger logger, Exception ex, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional BDD sandbox bridge unavailable for '{FeaturePath}'; using structural check.")]
    private static partial void Log_Optional_bdd_bridge_fallback(ILogger logger, Exception ex, string featurePath);
}
