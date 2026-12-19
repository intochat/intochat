using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance.Application;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class BrainMindScorecardProjector
{
    private static readonly TimeSpan VizMinInterval = TimeSpan.FromMilliseconds(150);

    public static PromotedSkillMeshBundle ExportSkillBundle(BrainMindAggregate agg)
    {
        var rules = agg.Arena.Rules.Values
            .Where(static r => r.VerificationScore >= BrainResonanceCoordinator.DefaultGateMinVerificationScore)
            .Select(r => new PortableRuleDescriptor(
                r,
                [.. agg.Arena.GetGovernedNodesForRule(r.RuleId).Where(static n => !n.StartsWith("cas:", StringComparison.Ordinal) && !n.StartsWith("ctx:", StringComparison.Ordinal))]))
            .ToArray();
        return new PromotedSkillMeshBundle(agg.BrainKey, agg.Clock.GetUtcNow().ToUnixTimeMilliseconds(), rules);
    }

    public static JarvisReadinessScorecard BuildReadinessScorecard(
        BrainMindAggregate agg,
        long system1Hits,
        long system2Escalations,
        long rejectedPoisonedRules,
        double lastFastPathLatencyMs,
        int totalEpisodesRecorded)
    {
        var totalTurns = system1Hits + system2Escalations;
        var nodeCount = agg.Arena.NodeCount;
        var edgeCount = agg.Arena.TotalEdgeCount;
        var ruleCount = agg.Arena.Rules.Count;
        var fractalDim = nodeCount <= 512 ? agg.Arena.ComputeBoxCountingFractalDimension() : agg.Arena.EstimateSampledFractalDimension();
        var csrBytes = (nodeCount * 36) + (edgeCount * 16) + (ruleCount * 256);

        return new JarvisReadinessScorecard(
            BrainId: agg.BrainKey,
            CurrentTick: agg.Arena.CurrentTick,
            KnotCount: nodeCount,
            EdgeCount: edgeCount,
            ConsolidatedPatternCount: agg.Arena.ConsolidatedPatterns.Count,
            PromotedRuleCount: ruleCount,
            RejectedPoisonedRuleCount: (int)rejectedPoisonedRules,
            System1FastPathHits: system1Hits,
            System2TeacherEscalations: system2Escalations,
            System1OffloadPercent: totalTurns == 0 ? 0.0 : 100.0 * system1Hits / totalTurns,
            FractalDimension: fractalDim,
            LastFastPathLatencyMs: lastFastPathLatencyMs,
            HeadMerkleCommitCid: agg.Arena.LastMerkleCommitCid,
            BytesPerEpisodeCompressionRatio: (double)csrBytes / Math.Max(1, totalEpisodesRecorded));
    }

    public static ResonanceVizDelta? TryBuildVizDelta(
        BrainMindAggregate agg,
        ResonanceWaveResult wave,
        long system1Hits,
        long system2Escalations,
        ref long lastVizUnixMs,
        bool force)
    {
        var nowMs = agg.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        if (!force && nowMs - lastVizUnixMs < (long)VizMinInterval.TotalMilliseconds && lastVizUnixMs != 0L) { return null; }
        lastVizUnixMs = nowMs;

        var activeIds = wave.ActiveKnots.Select(static k => k.KnotId).ToHashSet(StringComparer.Ordinal);
        var edges = agg.Arena.SnapshotEdges(maxEdges: 1024)
            .OrderByDescending(e => (e.Weight < 0f ? 2 : 0) + (activeIds.Contains(e.FromId) ? 1 : 0) + (activeIds.Contains(e.ToId) ? 1 : 0))
            .Take(256)
            .ToArray();

        return new ResonanceVizDelta(
            agg.BrainKey, wave.Tick, wave.ActiveRatio, wave.FractalDimension,
            [.. wave.ActiveKnots.Select(n => (n.KnotId, n.Activation, agg.Arena.TryGetKnotSlot(n.KnotId, out var slot) ? slot.HierarchyLevel : 0))],
            edges, wave.Patterns, nowMs,
            System1OffloadRatio: (system1Hits + system2Escalations) == 0 ? 0.0 : (double)system1Hits / (system1Hits + system2Escalations),
            PromotedRuleCount: agg.Arena.Rules.Count);
    }
}
