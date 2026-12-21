using System.Diagnostics;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Prompts;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class BrainMindRuleEvaluator
{
    public static async ValueTask<ResonanceWaveResult> ResonateAsync(
        BrainMindAggregate mind,
        IReadOnlyList<float[]> compassEmbeddings,
        string? lexicalQuery,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds,
        bool learnHebbian,
        int topKSpotlight,
        ContextKnot? contextRay,
        bool forceVizPublish,
        CancellationToken ct)
    {
        await mind.EnsureHydratedAsync(ct);
        var centroid = ResonanceArena.ComputeParallelCentroid(compassEmbeddings, targetDimensions: 0, aligner: mind.Aligner);
        var seeds = new List<(string NodeId, float Activation)>();

        var hits = await mind.Repository.SearchSpotlightAsync(mind.Brain, centroid, lexicalQuery, topKSpotlight, ct);
        foreach (var h in hits) { seeds.Add((h.EntryId, (float)Math.Clamp(h.Score, 0.25, 1.0))); }
        if (extraSeeds is not null) { seeds.AddRange(extraSeeds); }

        if (learnHebbian && contextRay is not null && seeds.Count > 0)
        {
            _ = mind.Arena.BindContextRay(contextRay, seeds.Select(static s => s.NodeId).Distinct(StringComparer.Ordinal), rayWeight: 0.68f);
            seeds.Add((contextRay.ContextId, 0.90f));
        }

        var wave = mind.Arena.Propagate(seeds, learnHebbian, computeFractalDimension: learnHebbian);
        mind.TryPublishVizDelta(wave, force: forceVizPublish);
        return wave;
    }

    public static async ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(
        BrainMindAggregate mind,
        string utterance,
        IReadOnlyList<float[]> compassEmbeddings,
        ContextKnot? contextRay,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await mind.EnsureHydratedAsync(ct);

        var conceptSeeds = ConceptTokenizer.ExtractSalientSeeds(mind.Arena, mind.OverrideTriggers, utterance);
        var utteranceConceptSet = conceptSeeds.Select(static s => s.KnotId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (extraSeeds is not null) { conceptSeeds.AddRange(extraSeeds); }

        var wave = await ResonateAsync(mind, compassEmbeddings, utterance, conceptSeeds, false, 10, contextRay, true, ct);
        var candidates = EvaluateRuleCandidates(mind, wave, utteranceConceptSet, conceptSeeds);
        if (candidates.Count == 0)
        {
            var (topoBlock, topoTools) = KnotTopologyProjector.ProjectSettledWave(mind.Arena, mind.ZettelsById, wave, queryConcepts: utteranceConceptSet);
            sw.Stop();
            return new SystemOneGateDecision(false, null, null, 0f, 0f, 0f, null, [], sw.Elapsed.TotalMilliseconds, wave, topoBlock, topoTools);
        }

        var ordered = candidates.OrderByDescending(static c => c.Activation * (0.5f + c.Cohesion)).ToArray();
        if (await SelectWinningRuleAsync(mind, utterance, wave, ordered, sw, ct) is { } winner)
        {
            return winner;
        }

        var (fallbackBlock, fallbackTools) = KnotTopologyProjector.ProjectSettledWave(mind.Arena, mind.ZettelsById, wave, queryConcepts: utteranceConceptSet);
        sw.Stop();
        var topFallback = ordered[0];
        return new SystemOneGateDecision(
            false, null, topFallback.Rule.RuleId, topFallback.Cohesion,
            ordered.Length > 1 ? topFallback.Activation - ordered[1].Activation : topFallback.Activation,
            topFallback.Inhibition, null, [], sw.Elapsed.TotalMilliseconds, wave, fallbackBlock, fallbackTools);
    }

    private static async ValueTask<SystemOneGateDecision?> SelectWinningRuleAsync(
        BrainMindAggregate mind,
        string utterance,
        ResonanceWaveResult wave,
        (RuleExpression Rule, float Activation, float Cohesion, float Inhibition)[] ordered,
        Stopwatch sw,
        CancellationToken ct)
    {
        var frontierDict = wave.ActiveKnots.ToDictionary(static n => n.KnotId, static n => n.Activation, StringComparer.Ordinal);
        for (var idx = 0; idx < Math.Min(16, ordered.Length); idx++)
        {
            var (candidateRule, candAct, candCohesion, candInhib) = ordered[idx];
            if (candCohesion < BrainResonanceCoordinator.DefaultGateMinCohesion) { continue; }

            var eval = await mind.RuleEvaluator.EvaluateRuleInJailAsync(candidateRule, utterance, frontierDict, timeoutMs: 75, ct: ct);
            if (!eval.Succeeded || eval.Abstained) { continue; }

            var nextAct = idx + 1 < ordered.Length ? ordered[idx + 1].Activation : 0f;
            var margin = idx + 1 < ordered.Length ? candAct - nextAct : candAct;
            if (idx + 1 < ordered.Length && margin < BrainResonanceCoordinator.DefaultGateRunnerUpMargin * 0.25f)
            {
                var runnerEval = await mind.RuleEvaluator.EvaluateRuleInJailAsync(ordered[idx + 1].Rule, utterance, frontierDict, timeoutMs: 50, ct: ct);
                if (runnerEval.Succeeded && !runnerEval.Abstained && margin < BrainResonanceCoordinator.DefaultGateRunnerUpMargin)
                {
                    break;
                }
            }

            sw.Stop();
            var elapsedMs = sw.Elapsed.TotalMilliseconds;
            mind.MarkFastPathHit(elapsedMs);
            _ = mind.Arena.Propagate([(candidateRule.RuleId, 0.95f)], learnHebbian: true, computeFractalDimension: false);
            mind.TryPublishVizDelta(wave, force: true);

            return new SystemOneGateDecision(
                HitFastPath: true, WinningPatternId: wave.Patterns.FirstOrDefault()?.PatternId,
                WinningRuleId: candidateRule.RuleId, PatternCohesion: candCohesion,
                RunnerUpMargin: Math.Max(margin, candAct - nextAct), NetInhibition: candInhib,
                GroundedReplyText: eval.ResponseText ?? TrimJsonQuotes(eval.ResultValueJson),
                PlannedCalls: eval.PlannedCalls, ElapsedMilliseconds: elapsedMs, Wave: wave);
        }

        return null;
    }

    private static List<(RuleExpression Rule, float Activation, float Cohesion, float Inhibition)> EvaluateRuleCandidates(
        BrainMindAggregate mind,
        ResonanceWaveResult wave,
        HashSet<string> utteranceConceptSet,
        IReadOnlyList<(string KnotId, float Activation)>? directSeeds)
    {
        var candidates = new List<(RuleExpression, float, float, float)>();
        var activeMap = wave.ActiveKnots.ToDictionary(static n => n.KnotId, static n => n.Activation, StringComparer.Ordinal);

        foreach (var rule in mind.Arena.Rules.Values)
        {
            if (rule.VerificationScore < BrainResonanceCoordinator.DefaultGateMinVerificationScore) { continue; }
            var netInhibition = ComputeEffectiveInhibition(mind, rule, wave, utteranceConceptSet, directSeeds);
            if (netInhibition <= -0.15f) { continue; }

            var (effectiveAct, cohesion) = ScoreRuleCandidate(mind.Arena, rule, wave, activeMap, utteranceConceptSet, netInhibition);
            if (effectiveAct >= mind.Arena.Parameters.ActivationThreshold)
            {
                candidates.Add((rule, effectiveAct, cohesion, netInhibition));
            }
        }

        return candidates;
    }

    private static float ComputeEffectiveInhibition(
        BrainMindAggregate mind,
        RuleExpression rule,
        ResonanceWaveResult wave,
        HashSet<string> utteranceConceptSet,
        IReadOnlyList<(string KnotId, float Activation)>? directSeeds)
    {
        var netInhibition = mind.Arena.ComputeNetInhibition(rule.RuleId, wave.ActiveKnots);
        if (directSeeds is { Count: > 0 })
        {
            netInhibition = Math.Min(netInhibition, mind.Arena.ComputeNetInhibition(rule.RuleId, directSeeds));
        }

        if (mind.OverrideTriggers.Any(ov => ov.InhibitedRules.Contains(rule.RuleId, StringComparer.Ordinal) && ov.TriggerConcepts.Any(utteranceConceptSet.Contains)))
        {
            netInhibition = Math.Min(netInhibition, -1.0f);
        }

        return netInhibition;
    }

    private static (float EffectiveAct, float Cohesion) ScoreRuleCandidate(
        ResonanceArena arena,
        RuleExpression rule,
        ResonanceWaveResult wave,
        Dictionary<string, float> activeMap,
        HashSet<string> utteranceConceptSet,
        float netInhibition)
    {
        activeMap.TryGetValue(rule.RuleId, out var directAct);
        var governed = arena.GetGovernedNodesForRule(rule.RuleId);
        var activeGovCount = 0;
        var govSum = 0f;
        foreach (var g in governed)
        {
            if (activeMap.TryGetValue(g, out var gAct) && gAct > 0f) { govSum += gAct; activeGovCount++; }
        }

        var specificity = ComputeAnchorSpecificityBonus(rule, utteranceConceptSet);
        var govMean = governed.Count == 0 ? 0f : govSum / governed.Count;
        var govPeak = activeGovCount == 0 ? 0f : govSum / activeGovCount * MathF.Min(1f, 0.65f + (0.35f * activeGovCount / Math.Max(1, governed.Count)));
        var govHits = Math.Max(govMean, govPeak);
        var effectiveAct = Math.Min(1.25f, Math.Max(directAct, govHits) + specificity) + netInhibition;
        var matchingPattern = wave.Patterns.FirstOrDefault(p => p.KnotIds.Contains(rule.RuleId, StringComparer.Ordinal))
            ?? wave.Patterns.OrderByDescending(static p => p.InternalCohesion).FirstOrDefault();
        return (effectiveAct, Math.Max(matchingPattern?.InternalCohesion ?? 0f, govHits));
    }

    private static float ComputeAnchorSpecificityBonus(RuleExpression rule, HashSet<string> utteranceConceptSet)
    {
        if (rule.ContextBindings is null || !rule.ContextBindings.TryGetValue("anchors", out var anchorCsv) || string.IsNullOrWhiteSpace(anchorCsv))
        {
            return 0f;
        }

        var total = 0;
        var matches = 0;
        foreach (var a in anchorCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            total++;
            if (utteranceConceptSet.Contains($"knot:{a}")) { matches++; }
        }

        return total == 0 ? 0f : 0.22f * ((float)matches / total);
    }

    private static string? TrimJsonQuotes(string? raw)
        => !string.IsNullOrEmpty(raw) && raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"'
            ? raw[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal)
            : raw;
}
