using System.Diagnostics;
using IntoChat.Graph;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Knowledge;

public sealed partial class KnowledgeArenaHost
{
    public async Task<bool> LearnReflexOutcomeAsync(
        BrainId brain,
        string utterance,
        string routeId,
        string groundedReply,
        float valence,
        string anchor = "conversations/main",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(utterance) || string.IsNullOrWhiteSpace(routeId)) { return false; }
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var seeds = ExtractSeeds(utterance);
            if (seeds.Length == 0) { return false; }
            var trimmedRoute = routeId.Trim();
            var normalizedAnchor = string.IsNullOrWhiteSpace(anchor) ? "conversations/main" : anchor.Trim();
            var mutated = valence >= 0f
                ? ReinforcePositiveReflex(arena, entry, seeds, trimmedRoute, groundedReply, valence, normalizedAnchor)
                : InhibitNegativeReflex(arena, entry, seeds, trimmedRoute, normalizedAnchor);
            if (mutated) { await _csrStore.SaveSnapshotAsync(brain, arena.ExportCsrBinary(), ct).ConfigureAwait(false); }
            return mutated;
        }
        finally { entry.Gate.Release(); }
    }

    public async Task<ResonanceFieldGateOutcome> EvaluateTurnAsync(
        BrainId brain, string utterance, string modality, string anchor, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var arena = await GetOrHydrateAsync(brain, ct).ConfigureAwait(false);
        var entry = _arenas[brain.Value];
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var seeds = ExtractSeeds(utterance);
            var wave = arena.Propagate(seeds, learnHebbian: false, computeFractalDimension: false);
            var winner = TryEvaluateTripleIntersection(arena, seeds, anchor);
            sw.Stop();
            var elapsedMs = sw.Elapsed.TotalMilliseconds;
            var topology = FormatTopologyBlock(modality, anchor, wave);

            if (winner is not null)
            {
                entry.System1FastPathHits++;
                entry.LastFastPathLatencyMs = elapsedMs;
                return new ResonanceFieldGateOutcome(
                    true, winner.Value.RuleId, winner.Value.Reply, [], topology, [winner.Value.RuleId], elapsedMs);
            }

            entry.System2TeacherEscalations++;
            return new ResonanceFieldGateOutcome(false, null, null, [], topology, null, elapsedMs);
        }
        finally { entry.Gate.Release(); }
    }

    private static bool ReinforcePositiveReflex(
        ResonanceArena arena, BrainArenaEntry entry, (string NodeId, float SeedActivation)[] seeds,
        string routeId, string groundedReply, float valence, string anchor)
    {
        var routeIdx = arena.EnsureKnot(routeId, KnotKind.Rule);
        var anchorIdx = arena.EnsureKnot(anchor, KnotKind.ContextRay);
        var weight = Math.Clamp(valence, 0.25f, 1.0f);
        var seedIds = new string[seeds.Length];
        for (var i = 0; i < seeds.Length; i++)
        {
            seedIds[i] = seeds[i].NodeId;
            HebbianPlasticity.UpsertDirectedEdge(arena, arena.EnsureKnot(seeds[i].NodeId, KnotKind.Sensory), routeIdx, weight);
        }

        HebbianPlasticity.UpsertDirectedEdge(arena, anchorIdx, routeIdx, weight);
        var score = Math.Clamp(valence, 0.76f, 1.0f);
        var bindings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["anchor"] = anchor,
            ["reply"] = groundedReply ?? string.Empty,
        };
        arena.RegisterRuleNode(new RuleExpression(routeId, groundedReply ?? string.Empty, seeds.Length, bindings, score, 1, VerificationScore: score), seedIds);
        entry.PersonalDeltaKnots.Add(routeId);
        return true;
    }

    private static bool InhibitNegativeReflex(
        ResonanceArena arena, BrainArenaEntry entry, (string NodeId, float SeedActivation)[] seeds, string routeId, string anchor)
    {
        var routeIdx = arena.EnsureKnot(routeId, KnotKind.Rule);
        var anchorIdx = arena.EnsureKnot(anchor, KnotKind.ContextRay);
        foreach (var (nodeId, _) in seeds)
        {
            HebbianPlasticity.UpsertDirectedEdge(arena, arena.EnsureKnot(nodeId, KnotKind.Sensory), routeIdx, -1.0f);
        }

        HebbianPlasticity.UpsertDirectedEdge(arena, anchorIdx, routeIdx, -1.0f);
        entry.RejectedPoisonedRuleCount++;
        return true;
    }

    private static (string RuleId, string Reply, float Score)? TryEvaluateTripleIntersection(
        ResonanceArena arena, (string NodeId, float SeedActivation)[] seeds, string anchor)
    {
        if (seeds.Length == 0 || arena.Rules.Count == 0) { return null; }
        var normalizedAnchor = string.IsNullOrWhiteSpace(anchor) ? "conversations/main" : anchor.Trim();
        (string RuleId, string Reply, float Score)? best = null;

        foreach (var (ruleId, rule) in arena.Rules)
        {
            if (IsInhibited(arena, seeds, normalizedAnchor, ruleId)) { continue; }
            var score = ComputeTripleIntersectionScore(arena, seeds, normalizedAnchor, rule);
            if (score > FastPathActivationThreshold && (best is null || score > best.Value.Score))
            {
                var reply = rule.ContextBindings.TryGetValue("reply", out var bound) && !string.IsNullOrWhiteSpace(bound)
                    ? bound
                    : rule.CSharpExpressionSource;
                best = (ruleId, reply, score);
            }
        }

        return best;
    }

    private static bool IsInhibited(
        ResonanceArena arena, (string NodeId, float SeedActivation)[] seeds, string anchor, string ruleId)
    {
        if (arena.GetEdgeWeight(anchor, ruleId) <= InhibitionBlockThreshold) { return true; }
        foreach (var (nodeId, _) in seeds)
        {
            if (arena.GetEdgeWeight(nodeId, ruleId) <= InhibitionBlockThreshold) { return true; }
        }

        return false;
    }

    private static float ComputeTripleIntersectionScore(
        ResonanceArena arena, (string NodeId, float SeedActivation)[] seeds, string anchor, RuleExpression rule)
    {
        var contextWeight = arena.GetEdgeWeight(anchor, rule.RuleId);
        if (contextWeight <= 0f) { return 0f; }

        var matched = 0;
        var sum = 0f;
        foreach (var (nodeId, _) in seeds)
        {
            var edgeWeight = arena.GetEdgeWeight(nodeId, rule.RuleId);
            if (edgeWeight > 0f) { matched++; sum += edgeWeight; }
        }

        if (matched == 0) { return 0f; }
        var seedCoverage = (float)matched / seeds.Length;
        var avgWeight = sum / matched;
        return seedCoverage * Math.Min(1.0f, (avgWeight + contextWeight) * 0.5f) * Math.Max(rule.VerificationScore, 0.76f);
    }

    private static string? FormatTopologyBlock(string modality, string anchor, ResonanceWaveResult wave)
    {
        var topKnots = wave.ActiveKnots.Take(8).Select(static n => $"{n.KnotId}:{n.Activation:F2}").ToArray();
        return topKnots.Length > 0 ? $"[GraphB:{modality}@{anchor}] {string.Join(", ", topKnots)}" : null;
    }
}
