using DigitalBrain;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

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
        _ = await resonance.Observe(new KnotObservation(overlayAnchor, KnotModality.StablePattern, casHash, overlayAnchor,
            [.. trackedKnots.Where(k => !string.Equals(k, overlayAnchor, StringComparison.Ordinal)).Take(24)], 1.15f,
            $"{bundle.Manifest.Title}: {bundle.Manifest.Summary}"), ct).ConfigureAwait(false);
        var (sz, sr) = await ImportScreenRoutingExpertiseAsync(resonance, bundle, skillId, overlayAnchor, mountedScreenKeys, trackedKnots, trackedRules, ct).ConfigureAwait(false);
        return (zettels + sz, rules + sr);
    }

    public async Task MountDecisionGateHeadsAsync(
        IDecisionGate? gate, List<CompiledDecisionHead> decodedHeads, List<string> mountedScreenKeys,
        SkillBundle bundle, string skillId, string overlayAnchor, SkillOverlayRecord? previous,
        HashSet<string> mountedHeadDomains, HashSet<string> preservedPersonalDomains, CancellationToken ct)
    {
        foreach (var screenKey in mountedScreenKeys)
        {
            var screenDomain = $"screen:{screenKey}";
            if (!decodedHeads.Any(h => string.Equals(h.Domain, screenDomain, StringComparison.OrdinalIgnoreCase)))
            {
                decodedHeads.Add(BuildScreenRoutingHead(skillId, screenKey, bundle.Manifest.Title, bundle.Manifest.Summary));
            }
        }
        if (gate is null || decodedHeads.Count == 0)
        {
            foreach (var h in decodedHeads) { mountedHeadDomains.Add(h.Domain); }
            return;
        }
        var ownedDomains = new HashSet<string>(previous?.HeadDomains ?? [], StringComparer.OrdinalIgnoreCase);
        var existingHeads = await gate.ReadHeadsAsync(ct).ConfigureAwait(false);
        foreach (var head in decodedHeads)
        {
            var hasExisting = existingHeads.Any(h => string.Equals(h.Domain, head.Domain, StringComparison.OrdinalIgnoreCase));
            var targetDomain = hasExisting && !ownedDomains.Contains(head.Domain) ? $"{overlayAnchor}:{head.Domain}" : head.Domain;
            if (hasExisting && !ownedDomains.Contains(head.Domain)) { preservedPersonalDomains.Add(head.Domain); }
            await MountSingleHeadAsync(gate, skillId, targetDomain, head, ct).ConfigureAwait(false);
            mountedHeadDomains.Add(targetDomain);
        }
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

    private async Task<(int Zettels, int Rules)> ImportScreenRoutingExpertiseAsync(
        IResonanceField resonance, SkillBundle bundle, string skillId, string overlayAnchor,
        List<string> mountedScreenKeys, HashSet<string> trackedKnots, HashSet<string> trackedRules, CancellationToken ct)
    {
        if (mountedScreenKeys.Count == 0) { return (0, 0); }
        var synthZettels = new List<GiExportedZettel>();
        var synthRules = new List<GiExportedRule>();
        foreach (var screenKey in mountedScreenKeys)
        {
            var token = SanitizeScreenToken(screenKey);
            var screenAnchor = $"screen:{screenKey}";
            string zettelId = $"zettel:screen:{token}", ruleId = $"rule:screen:{token}";
            var hadZettel = trackedKnots.Contains(zettelId) || (bundle.Expertise?.Zettels ?? []).Any(z => string.Equals(z.KnotId, zettelId, StringComparison.OrdinalIgnoreCase));
            trackedKnots.UnionWith([screenAnchor, zettelId, ruleId]);
            trackedRules.Add(ruleId);
            if (!hadZettel)
            {
                synthZettels.Add(new(zettelId, $"DynamicScreen '{screenKey}' for {bundle.Manifest.Title}: {bundle.Manifest.Summary}",
                    KnotModality.StablePattern, screenAnchor, [overlayAnchor, screenAnchor], 0.96f));
            }
            if (!(bundle.Expertise?.Rules ?? []).Any(r => string.Equals(r.RuleId, ruleId, StringComparison.OrdinalIgnoreCase)))
            {
                synthRules.Add(new(ruleId, SkillActivationPipeline.BuildScreenRoutingRuleExpression(screenKey, skillId), 1,
                    [new("screenKey", screenKey), new("skillId", skillId)], 0.98f, 1, [overlayAnchor, screenAnchor]));
            }
        }
        if (synthZettels.Count > 0 || synthRules.Count > 0)
        {
            _ = await resonance.ImportExperienceExpertise(new(overlayAnchor, clock.GetUtcNow().ToUnixTimeMilliseconds(),
                [.. synthZettels], [.. synthRules]), overlayAnchor, ct).ConfigureAwait(false);
        }
        return (synthZettels.Count, synthRules.Count);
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

    private static async Task MountSingleHeadAsync(IDecisionGate gate, string skillId, string targetDomain, CompiledDecisionHead head, CancellationToken ct)
    {
        if (head.Actions.Length == 0 || head.Tag.Dimensions <= 0) { return; }
        var dim = head.Tag.Dimensions;
        var aCount = head.Actions.Length;
        var mountedHead = string.Equals(targetDomain, head.Domain, StringComparison.Ordinal) ? head : head with { Domain = targetDomain };
        var prototypes = ExtractActionPrototypes(mountedHead, dim, aCount);
        var flat = new float[aCount * dim];
        for (var a = 0; a < aCount; a++) { Array.Copy(prototypes[a], 0, flat, a * dim, dim); }
        await gate.MountSkillHeadAsync(skillId, SkillWeightSerializer.ToDto(mountedHead), flat, mountedHead.Actions, ct).ConfigureAwait(false);
    }

    private static float[][] ExtractActionPrototypes(CompiledDecisionHead head, int dim, int aCount)
    {
        var result = new float[aCount][];
        for (var a = 0; a < aCount; a++)
        {
            var proto = new float[dim];
            if (head.Kind is HeadKind.Rank16BilinearAwr or HeadKind.Rank16BilinearBc)
            {
                FillBilinearPrototype(head, proto, a, dim, aCount);
            }
            else if ((a * dim) + dim <= head.Weights.Length)
            {
                Array.Copy(head.Weights, a * dim, proto, 0, dim);
            }
            SimdOutcomeSlab.NormalizeInPlace(proto);
            result[a] = proto;
        }
        return result;
    }

    private static void FillBilinearPrototype(CompiledDecisionHead head, float[] proto, int actionIdx, int dim, int aCount)
    {
        const int rank = CompiledDecisionHead.BilinearRank;
        var uLen = aCount * rank;
        for (var r = 0; r < rank; r++)
        {
            var uVal = (actionIdx * rank) + r < head.Weights.Length ? head.Weights[(actionIdx * rank) + r] : 0f;
            var vOff = uLen + (r * dim);
            if (vOff + dim <= head.Weights.Length) { for (var d = 0; d < dim; d++) { proto[d] += uVal * head.Weights[vOff + d]; } }
        }
    }

    private static CompiledDecisionHead BuildScreenRoutingHead(string skillId, string screenKey, string title, string summary)
    {
        const int dim = ProcrustesCompassAligner.CanonicalDimensions;
        string[] actions = [$"open-screen:{screenKey}"];
        var embedded = HybridMemoryEmbedder.LocalDeterministicEmbed($"{title} {summary} {screenKey} {skillId}".Trim());
        var weights = new float[dim];
        Array.Copy(embedded, weights, Math.Min(embedded.Length, dim));
        SimdOutcomeSlab.NormalizeInPlace(weights);
        var tag = new VectorTag("screen-router-384", 1, "aligned-384", dim, ["screen", "skill"]);
        float[] biases = [0.25f];
        var sha = CompiledDecisionHead.ComputeWeightsSha256(HeadKind.LinearChoice, tag, actions, weights, biases, 1.0f, 0.25f);
        return new($"screen-router:{SanitizeScreenToken(screenKey)}", $"screen:{screenKey}", HeadKind.LinearChoice,
            tag, actions, weights, biases, 1.0f, 0.25f, 0.01, true, sha);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IBehaviorHost mount skipped in minimal test host for '{ScriptId}'.")]
    private static partial void LogOptionalMountSkipped(ILogger logger, Exception ex, string scriptId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Capability satisfaction check fell back to local contract probe for '{Contract}'.")]
    private static partial void LogSatisfactionFallback(ILogger logger, Exception ex, string contract);
}
