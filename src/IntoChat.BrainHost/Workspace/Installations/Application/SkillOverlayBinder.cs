using IntoChat.Graph;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps.Installations;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Modules.Behaviors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

internal sealed partial class SkillOverlayBinder(
    IServiceProvider? services,
    ICapabilitySatisfaction? satisfaction,
    TimeProvider clock,
    ILogger logger)
{
    public async Task<(string[] Bound, string[] Missing)> BindEntityContractsAsync(
        string brainId, string[] requiredContracts, Func<string, bool> localFallback, CancellationToken ct)
    {
        if (requiredContracts.Length == 0) { return ([], []); }
        var sat = satisfaction ?? services?.GetService<ICapabilitySatisfaction>();
        if (sat is null && services?.GetService<INeuronProxies>() is { } proxies)
        {
            sat = new ConnectedModuleSatisfaction(proxies, services);
        }
        var bound = new List<string>(requiredContracts.Length);
        var missing = new List<string>();
        foreach (var raw in requiredContracts)
        {
            if (string.IsNullOrWhiteSpace(raw)) { continue; }
            var contract = raw.Trim();
            var ok = await CheckSatisfactionAsync(sat, brainId, contract, localFallback, ct).ConfigureAwait(false);
            if (ok) { bound.Add(contract); }
            else if (contract.StartsWith("entity.", StringComparison.OrdinalIgnoreCase)) { missing.Add(contract); }
        }
        return ([.. bound], [.. missing]);
    }

    public async Task<(int Zettels, int Rules)> ImportResonanceAsync(
        IResonanceField resonance, SkillBundle bundle, string skillId, string overlayAnchor, string casHash,
        List<string> mountedScreenKeys, HashSet<string> trackedKnots, HashSet<string> trackedRules, CancellationToken ct)
    {
        int zettels = 0, rules = 0;
        if (bundle.Expertise is not null)
        {
            var anchored = AnchorRules(bundle.Expertise, overlayAnchor);
            _ = await resonance.ImportExperienceExpertise(anchored, overlayAnchor, ct).ConfigureAwait(false);
            foreach (var z in bundle.Expertise.Zettels ?? []) { if (!string.IsNullOrWhiteSpace(z.KnotId)) { trackedKnots.Add(z.KnotId.Trim()); zettels++; } }
            foreach (var r in bundle.Expertise.Rules ?? []) { if (!string.IsNullOrWhiteSpace(r.RuleId)) { trackedRules.Add(r.RuleId.Trim()); trackedKnots.Add(r.RuleId.Trim()); rules++; } }
        }
        if (bundle.PortableGraph is { } pg && ((pg.Synapses?.Length ?? 0) > 0 || (pg.Recipes?.Length ?? 0) > 0))
        {
            _ = await resonance.ImportKnowledgeGraph(pg with { Scripts = [] }, mountScripts: false, ct).ConfigureAwait(false);
        }
        _ = await resonance.Observe(new KnotObservation(overlayAnchor, KnotModality.StablePattern, casHash, overlayAnchor,
            [.. trackedKnots.Where(k => !string.Equals(k, overlayAnchor, StringComparison.Ordinal)).Take(24)], null, 1.15f,
            $"{bundle.Manifest.Title}: {bundle.Manifest.Summary}"), ct).ConfigureAwait(false);
        var (sz, sr) = (0, 0);
        return (zettels + sz, rules + sr);
    }

    public async Task<SkillMasteryReport?> MountScriptsAsync(
        IBehaviorHost? host, Func<string, ISkill>? resolveSkill, SkillBundle bundle, string skillId, string overlayAnchor,
        string[] boundEntities, HashSet<string> trackedScripts, HashSet<string> trackedKnots, CancellationToken ct)
    {
        foreach (var script in bundle.Scripts ?? [])
        {
            if (string.IsNullOrWhiteSpace(script.ScriptId)) { continue; }
            if (host is null) { trackedScripts.Add(script.ScriptId); continue; }
            var sha = CanonicalSha256.Hex(script.Source ?? string.Empty);
            try
            {
                var res = await host.Mount(script.ScriptId, script.Source ?? string.Empty, sha, experienceId: overlayAnchor, ct: ct).ConfigureAwait(false);
                if (!res.Succeeded)
                {
                    return SkillActivationPipeline.FailMastery(skillId, true,
                        $"Could not mount skill script '{script.ScriptId}': {string.Join("; ", res.Errors)}", true, boundEntities);
                }
                trackedScripts.Add(script.ScriptId);
                trackedKnots.Add($"skill:{script.ScriptId}");
                await SyncSkillRegistryAsync(resolveSkill, bundle, script, sha, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                LogOptionalMountSkipped(logger, ex, script.ScriptId);
                trackedScripts.Add(script.ScriptId);
            }
        }
        return null;
    }

    public async Task SeedOwnerRulesAsync(
        IMemory? memory, SkillBundle bundle, string skillId, string overlayAnchor, HashSet<string> trackedRuleIds, CancellationToken ct)
    {
        if (memory is null || bundle.OwnerRules is not { Length: > 0 }) { return; }
        var scopes = string.Equals(skillId, SkillIdentityMigration.SoftwareEngineeringSkillId, StringComparison.OrdinalIgnoreCase)
            ? new[] { overlayAnchor, "experience:software-engineering" }
            : [overlayAnchor];
        foreach (var memScope in scopes)
        {
            foreach (var oldRule in await memory.ListRules(memScope, ct).ConfigureAwait(false)) { _ = await memory.Delete(oldRule.Id, ct).ConfigureAwait(false); }
            foreach (var rule in bundle.OwnerRules)
            {
                if (string.IsNullOrWhiteSpace(rule.Subject) || string.IsNullOrWhiteSpace(rule.RuleText)) { continue; }
                var saved = await memory.RememberRule(rule.Subject.Trim(), rule.RuleText.Trim(), scope: memScope, importance: Math.Clamp(rule.Importance, 1, 10)).ConfigureAwait(false);
                trackedRuleIds.Add(saved.Id);
            }
        }
    }

    public static string SanitizeScreenToken(string raw)
    {
        var chars = raw.Trim().Select(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray();
        var clean = new string(chars).Trim('-');
        return string.IsNullOrWhiteSpace(clean) ? "screen" : clean.ToLowerInvariant();
    }

    private async Task<bool> CheckSatisfactionAsync(
        ICapabilitySatisfaction? sat, string brainId, string contract, Func<string, bool> localFallback, CancellationToken ct)
    {
        if (sat is not null)
        {
            try { if (await sat.Satisfied(brainId, contract, ct).ConfigureAwait(false)) { return true; } }
            catch (Exception ex) when (ex is not OperationCanceledException) { LogSatisfactionFallback(logger, ex, contract); }
        }
        return localFallback(contract);
    }

    private async Task SyncSkillRegistryAsync(Func<string, ISkill>? resolveSkill, SkillBundle bundle, ExperienceBehaviorScript script, string sha, CancellationToken ct)
    {
        if (resolveSkill is null) { return; }
        try
        {
            await resolveSkill(IScriptCursor.Name(script.ScriptId)).SyncInstalled(new SkillInstalledSeed(
                bundle.Manifest.Title, bundle.Manifest.Summary, script.Source ?? string.Empty,
                CapabilityActivationProjection.MatchFeatureForScript(bundle.FeatureFiles, script.ScriptId),
                sha, bundle.Manifest.RequiredEntityContracts ?? []), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { LogOptionalMountSkipped(logger, ex, script.ScriptId); }
    }

    private static GiExportedExpertisePack AnchorRules(GiExportedExpertisePack pack, string overlayAnchor) => pack with
    {
        Rules = [.. (pack.Rules ?? []).Select(r => (r.KnotAnchors ?? []).Contains(overlayAnchor, StringComparer.OrdinalIgnoreCase)
            ? r : r with { KnotAnchors = [.. r.KnotAnchors ?? [], overlayAnchor] })],
    };

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IBehaviorHost mount skipped in minimal test host for '{ScriptId}'.")]
    private static partial void LogOptionalMountSkipped(ILogger logger, Exception ex, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Capability satisfaction check fell back to local contract probe for '{Contract}'.")]
    private static partial void LogSatisfactionFallback(ILogger logger, Exception ex, string contract);
}
