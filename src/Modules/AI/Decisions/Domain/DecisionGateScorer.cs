using IntoChat.OS.Contracts.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Perception;

namespace IntoChat.OS.Modules.AI.Decisions;

internal static class DecisionGateScorer
{
    public const string DefaultEncoder = "deterministic-384";
    public const string DefaultRepresentation = "aligned-384";

    public static bool TryEvalPersonalHead(
        DecisionGateEngine.DomainCaches caches,
        string domain,
        float[] featureVec,
        string? explicitRep,
        string[]? candidates,
        out CompiledDecisionHead? head,
        out DecisionGateEngine.LocalEvalOutcome outcome)
    {
        if (!TryResolvePersonalHead(caches, domain, featureVec.Length, explicitRep, out head, out var cacheDomain)) { outcome = default!; return false; }

        if (explicitRep is not null)
        {
            if (!string.IsNullOrWhiteSpace(explicitRep) && !string.Equals(head!.Tag.Representation, explicitRep.Trim(), StringComparison.Ordinal))
            { throw new InvalidOperationException($"VectorTag Representation mismatch for domain '{domain}': expected '{head.Tag.Representation}', got '{explicitRep}'."); }
            if (featureVec.Length != head!.Tag.Dimensions)
            { throw new InvalidOperationException($"VectorTag Dimensions mismatch for domain '{domain}': expected {head.Tag.Dimensions}, got {featureVec.Length}."); }
        }

        if (featureVec.Length != head!.Tag.Dimensions || !PassesOodCheck(caches, cacheDomain, head.Tag.Dimensions, featureVec)) { outcome = default!; return false; }

        var eval = head.Evaluate(featureVec, candidateActions: candidates);
        if (!eval.Abstained && !string.IsNullOrWhiteSpace(eval.ChosenAction)) { outcome = new DecisionGateEngine.LocalEvalOutcome(domain, true, eval.ChosenAction, eval.Confidence, "venn-head", head.IsCalibrated); return true; }

        outcome = default!;
        return false;
    }

    public static bool TryEvalSkillOverlays(
        DecisionGateEngine.DomainCaches caches,
        string domain,
        float[] featureVec,
        string? explicitRep,
        string[]? candidates,
        out DecisionGateEngine.LocalEvalOutcome outcome)
    {
        outcome = default!;
        if (!caches.SkillOverlaysByDomain.TryGetValue(domain, out var overlays) || overlays.Count == 0) { return false; }

        HeadEvaluationResult? bestEval = null;
        CompiledSkillOverlay? bestOverlay = null;
        foreach (var ov in overlays)
        {
            if (!string.IsNullOrWhiteSpace(explicitRep) && !string.Equals(ov.Head.Tag.Representation, explicitRep.Trim(), StringComparison.Ordinal)) { continue; }
            if (featureVec.Length != ov.Head.Tag.Dimensions) { continue; }
            if (ov.CentroidSlab is { Count: > 0 } cSlab && cSlab.Dimensions == featureVec.Length)
            {
                var hits = cSlab.ScoreTopK(featureVec, topK: 1);
                if (hits.Length == 0 || hits[0].Similarity < ov.OodFloor) { continue; }
            }

            var eval = ov.Head.Evaluate(featureVec, candidateActions: candidates);
            if (!eval.Abstained && !string.IsNullOrWhiteSpace(eval.ChosenAction) && (bestEval is null || eval.Confidence > bestEval.Confidence))
            {
                bestEval = eval;
                bestOverlay = ov;
            }
        }

        if (bestEval is null || bestOverlay is null || string.IsNullOrWhiteSpace(bestEval.ChosenAction)) { return false; }
        outcome = new DecisionGateEngine.LocalEvalOutcome(domain, true, bestEval.ChosenAction, bestEval.Confidence, "venn-head", bestOverlay.Head.IsCalibrated);
        return true;
    }

    public static DecisionGateEngine.LocalEvalOutcome TryEvalOutcomeSlab(
        DecisionGateEngine.DomainCaches caches,
        string domain,
        float[] featureVec,
        bool hasVec,
        VectorTag queryTag,
        string[]? candidateActions,
        bool calibrated)
    {
        if (!caches.OutcomeSlabs.TryGetValue(domain, out var slab) || slab.Count == 0) { return new DecisionGateEngine.LocalEvalOutcome(domain, false, null, 0.0, null, calibrated); }
        if (hasVec && !string.IsNullOrWhiteSpace(queryTag.Representation)) { slab.Tag.EnsureCompatible(queryTag); }
        if (featureVec.Length != slab.Dimensions) { return new DecisionGateEngine.LocalEvalOutcome(domain, false, null, 0.0, null, calibrated); }

        var minCos = caches.CentroidOodFloors.TryGetValue(domain, out var floor) ? MathF.Max(slab.Dimensions <= 64 ? 0.72f : 0.42f, floor) : (slab.Dimensions <= 64 ? 0.72f : 0.42f);
        var hits = slab.ScoreTopK(featureVec, topK: 8);
        var allowed = candidateActions is { Length: > 0 } ? candidateActions.ToHashSet(StringComparer.Ordinal) : null;
        var (bestAction, bestScore) = AggregateOutcomeHits(hits, minCos, allowed);
        return bestAction is not null && bestScore >= 0.55
            ? new DecisionGateEngine.LocalEvalOutcome(domain, true, bestAction, bestScore, "outcome-store", calibrated)
            : new DecisionGateEngine.LocalEvalOutcome(domain, false, null, 0.0, null, calibrated);
    }

    public static void RebuildDomainSlabs(DecisionGateEngine.DomainCaches caches, string domain, DecisionOutcomeRecord[] items)
    {
        var refItem = items[^1];
        var tag = new VectorTag(refItem.Representation, 1, refItem.Representation, Math.Max(1, refItem.Vector.Length), ["context"]);
        var slab = new SimdOutcomeSlab(tag, Math.Max(16, items.Length));
        var compatible = new List<DecisionOutcomeRecord>(items.Length);
        foreach (var item in items)
        {
            if (item.Vector.Length == tag.Dimensions && string.Equals(item.Representation, tag.Representation, StringComparison.Ordinal))
            { slab.Add(item.Vector, item.Action, item.OutcomeScore, tag); compatible.Add(item); }
        }

        caches.OutcomeSlabs.Set(domain, slab);
        var positives = compatible.Where(static i => i.OutcomeScore > 0.0).ToArray();
        if (positives.Length == 0) { return; }

        var centroidSlab = BuildCentroidSlab(tag, positives);
        caches.CentroidSlabs.Set(domain, centroidSlab);
        var minSim = positives.Select(r => centroidSlab.ScoreTopK(r.Vector, topK: 1).FirstOrDefault().Similarity).DefaultIfEmpty(float.MaxValue).Min();
        if (minSim < float.MaxValue)
        {
            caches.CentroidOodFloors.Set(domain, Math.Clamp(MathF.Max(tag.Dimensions <= 64 ? 0.50f : 0.16f, minSim * 0.55f), 0.12f, 0.72f));
        }
    }

    public static void CacheSkillOverlays(DecisionGateEngine.DomainCaches caches, SkillMountedHead[] skillHeads)
    {
        foreach (var entry in skillHeads)
        {
            if (entry.Inhibited) { continue; }
            var head = DecisionHeadCompiler.FromDto(entry.Head);
            var (slab, floor) = DecisionHeadCompiler.BuildSkillPrototypeOverlay(head, entry.PrototypeVectors, entry.PrototypeActions);
            var overlay = new CompiledSkillOverlay(entry.SkillId, head, slab, floor);
            caches.SkillOverlaysByDomain.GetOrAdd(entry.SkillDomainKey, static _ => []).Add(overlay);
            if (string.IsNullOrWhiteSpace(entry.SkillId)) { continue; }
            caches.DomainToSkillIds.GetOrAdd(entry.SkillDomainKey, static _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(entry.SkillId);
            if (!string.Equals(entry.SkillId, entry.SkillDomainKey, StringComparison.OrdinalIgnoreCase))
            {
                caches.SkillOverlaysByDomain.GetOrAdd(entry.SkillId, static _ => []).Add(overlay);
            }
        }
    }

    public static void MergeSkillOverlayCentroids(DecisionGateEngine.DomainCaches caches, string headDomain, CompiledDecisionHead compiledHead)
    {
        if (!caches.SkillOverlaysByDomain.TryGetValue(headDomain, out var overlays) || overlays.Count == 0) { return; }
        var d = compiledHead.Tag.Dimensions;
        var merged = new SimdOutcomeSlab(compiledHead.Tag, Math.Max(8, overlays.Count * 6 + 4));
        if (caches.CentroidSlabs.TryGetValue(headDomain, out var existing) && existing.Dimensions == d)
        {
            for (var r = 0; r < existing.Count; r++) { merged.Add(existing.GetRow(r), existing.GetAction(r), 1.0, compiledHead.Tag); }
        }

        var minFloor = caches.CentroidOodFloors.GetValueOrDefault(headDomain, d <= 64 ? 0.50f : 0.16f);
        foreach (var ov in overlays)
        {
            if (ov.CentroidSlab is { Count: > 0 } s && s.Dimensions == d)
            {
                for (var r = 0; r < s.Count; r++) { merged.Add(s.GetRow(r), s.GetAction(r), 1.0, compiledHead.Tag); }
                minFloor = Math.Min(minFloor, ov.OodFloor);
            }
        }

        if (merged.Count > 0) { caches.CentroidSlabs.Set(headDomain, merged); caches.CentroidOodFloors.Set(headDomain, minFloor); }
    }

    public static float[] NormalizeCopy(float[] vector)
    {
        var copy = (float[])vector.Clone();
        EntityPerceptionService.NormalizeUnitL2(copy);
        return copy;
    }

    private static bool PassesOodCheck(DecisionGateEngine.DomainCaches caches, string cacheDomain, int dim, float[] featureVec)
    {
        if (!caches.CentroidSlabs.TryGetValue(cacheDomain, out var slab) || slab.Count == 0 || slab.Dimensions != dim) { return true; }
        var hits = slab.ScoreTopK(featureVec, topK: 1);
        var floor = caches.CentroidOodFloors.GetValueOrDefault(cacheDomain, dim <= 64 ? 0.50f : 0.16f);
        return hits.Length > 0 && hits[0].Similarity >= floor;
    }

private static bool TryResolvePersonalHead(DecisionGateEngine.DomainCaches caches, string domain, int dim, string? explicitRep, out CompiledDecisionHead? head, out string cacheDomain)
    {
        var rep = string.IsNullOrWhiteSpace(explicitRep) ? null : explicitRep.Trim();
        CompiledDecisionHead? best = null;
        var bestDomain = domain;
        var bestVer = -1;
        if (caches.Compiled.TryGetValue(domain, out var direct)) { best = direct; bestVer = ParseCompileVersion(direct); }

        if (caches.DomainToSkillIds.TryGetValue(domain, out var skillIds))
        {
            foreach (var skillId in skillIds)
            {
                if (!caches.Compiled.TryGetValue(skillId, out var sHead) || sHead.Tag.Dimensions != dim || (rep is not null && !string.Equals(sHead.Tag.Representation, rep, StringComparison.Ordinal))) { continue; }
                var ver = ParseCompileVersion(sHead);
                if (best is null || ver > bestVer) { best = sHead; bestDomain = skillId; bestVer = ver; }
            }
        }

        head = best;
        cacheDomain = bestDomain;
        return best is not null;
    }

    private static int ParseCompileVersion(CompiledDecisionHead head)
    {
        var idx = head.HeadId.LastIndexOf(":compiled:v", StringComparison.OrdinalIgnoreCase);
        return idx >= 0 && int.TryParse(head.HeadId[(idx + ":compiled:v".Length)..], out var v) ? v : 0;
    }
    private static (string? BestAction, double BestScore) AggregateOutcomeHits(SimdSlabHit[] hits, float minCos, HashSet<string>? allowed)
    {
        var scores = new Dictionary<string, (double Weighted, double Weights, float MaxSim)>(StringComparer.Ordinal);
        foreach (var hit in hits)
        {
            if (hit.Similarity < minCos || hit.OutcomeScore <= 0.0 || (allowed is not null && !allowed.Contains(hit.Action))) { continue; }
            var w = (double)hit.Similarity * hit.Similarity;
            var cur = scores.GetValueOrDefault(hit.Action);
            scores[hit.Action] = (cur.Weighted + (hit.OutcomeScore * w), cur.Weights + w, MathF.Max(cur.MaxSim, hit.Similarity));
        }

        string? bestAction = null;
        var bestScore = 0.0;
        foreach (var (action, agg) in scores)
        {
            var combined = Math.Clamp((0.5 * agg.MaxSim) + (0.5 * (agg.Weights > 0 ? agg.Weighted / agg.Weights : 0)), 0.0, 1.0);
            if (combined > bestScore) { bestScore = combined; bestAction = action; }
        }

        return (bestAction, bestScore);
    }

    private static SimdOutcomeSlab BuildCentroidSlab(VectorTag tag, DecisionOutcomeRecord[] positives)
    {
        var groups = positives.GroupBy(static i => i.Action, StringComparer.Ordinal).ToArray();
        var slab = new SimdOutcomeSlab(tag, Math.Max(4, groups.Length));
        foreach (var g in groups)
        {
            var centroid = new float[tag.Dimensions];
            foreach (var row in g) { for (var d = 0; d < tag.Dimensions; d++) { centroid[d] += row.Vector[d]; } }
            EntityPerceptionService.NormalizeUnitL2(centroid);
            slab.Add(centroid, g.Key, 1.0, tag);
        }

        return slab;
    }
}
