using DigitalBrain.Decisions;

namespace DigitalBrain.Graph;

internal static class PatternConsolidator
{
    public static void HydrateTail(ResonanceArena arena, CsrPersistedTail? tail)
    {
        if (tail is null) { return; }
        arena._consolidatedPatterns.AddRange(tail.Patterns);
        foreach (var r in tail.Rules)
        {
            arena._rules[r.RuleId] = r;
            RestoreRuleGovernance(arena, r, tail.RuleGovernedNodes);
        }
        arena.LastMerkleCommitCid = tail.ParentMerkleCommitCid;
    }

    private static void RestoreRuleGovernance(ResonanceArena arena, RuleExpression r, Dictionary<string, List<string>>? persistedMap)
    {
        var governed = persistedMap is not null && persistedMap.TryGetValue(r.RuleId, out var persistedGov) && persistedGov.Count > 0
            ? [.. persistedGov]
            : ExtractAnchorOrEdgeTargets(arena, r);
        arena._ruleGovernedNodes[r.RuleId] = governed;
        if (governed.Count == 0 || !arena._indexById.TryGetValue(r.RuleId, out var ruleNodeIdx)) { return; }
        foreach (var target in governed)
        {
            if (arena._indexById.TryGetValue(target, out var tIdx))
            {
                HebbianPlasticity.UpsertDirectedEdge(arena, ruleNodeIdx, tIdx, Math.Clamp(r.Score, 0.25f, arena.Parameters.MaxEdgeWeight));
                HebbianPlasticity.UpsertDirectedEdge(arena, tIdx, ruleNodeIdx, Math.Clamp(r.Score * 0.80f, 0.25f, arena.Parameters.MaxEdgeWeight));
            }
        }
    }

    private static List<string> ExtractAnchorOrEdgeTargets(ResonanceArena arena, RuleExpression r)
    {
        var governed = new List<string>();
        if (r.ContextBindings is not null && r.ContextBindings.TryGetValue("anchors", out var anchorCsv) && !string.IsNullOrWhiteSpace(anchorCsv))
        {
            foreach (var a in anchorCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var conceptId = $"concept:{a.ToLowerInvariant()}";
                if (arena._indexById.ContainsKey(conceptId)) { governed.Add(conceptId); }
            }
        }
        if (governed.Count > 0 || !arena._indexById.TryGetValue(r.RuleId, out var rIdx)) { return governed; }
        HebbianPlasticity.ForEachEdge(arena, rIdx, edge =>
        {
            var id = arena._meta[edge.TargetIndex].Id;
            if (edge.Weight > 0f && !governed.Contains(id, StringComparer.Ordinal)) { governed.Add(id); }
        });
        return governed;
    }

    public static string PromotePatternToHigherLevel(ResonanceArena arena, StablePattern pattern, string? customNodeId)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var nextLevel = pattern.HierarchyLevel + 1;
        var promotedId = string.IsNullOrWhiteSpace(customNodeId) ? $"L{nextLevel}:{pattern.PatternId}" : customNodeId.Trim();
        var pIdx = arena.EnsureNode(promotedId, KnotKind.Abstraction, hierarchyLevel: nextLevel);
        foreach (var memberId in pattern.KnotIds)
        {
            var mIdx = arena.EnsureNode(memberId);
            HebbianPlasticity.UpsertDirectedEdge(arena, pIdx, mIdx, 0.65f);
            HebbianPlasticity.UpsertDirectedEdge(arena, mIdx, pIdx, 0.65f);
            HebbianPlasticity.EnforceRowExcitatoryBudget(arena, mIdx);
        }
        HebbianPlasticity.EnforceRowExcitatoryBudget(arena, pIdx);
        return promotedId;
    }

    public static float[] ComputeParallelCentroid(IReadOnlyList<float[]> compassEmbeddings, int targetDimensions, ProcrustesCompassAligner? aligner)
    {
        ArgumentNullException.ThrowIfNull(compassEmbeddings);
        var valid = compassEmbeddings.Where(static v => v is { Length: > 0 }).ToArray();
        if (valid.Length == 0) { return []; }
        if (aligner is not null) { return aligner.ComputeAlignedCentroid(valid); }
        var firstLen = valid[0].Length;
        var dim = targetDimensions > 0 ? targetDimensions
            : (valid.All(v => v.Length == firstLen) ? firstLen : Math.Min(ProcrustesCompassAligner.CanonicalDimensions, valid.Max(static v => v.Length)));
        var sum = new float[dim];
        foreach (var vec in valid)
        {
            var projected = ProjectCentroidMember(vec, dim);
            VectorKernels.NormalizeInPlace(projected);
            for (var d = 0; d < dim; d++) { sum[d] += projected[d]; }
        }
        var invK = 1f / valid.Length;
        for (var d = 0; d < dim; d++) { sum[d] *= invK; }
        VectorKernels.NormalizeInPlace(sum);
        return sum;
    }

    private static float[] ProjectCentroidMember(float[] vec, int dim)
    {
        if (vec.Length == dim) { return [.. vec]; }
        if (vec.Length % dim == 0 && vec.Length <= dim * 4)
        {
            var folded = new float[dim];
            for (var i = 0; i < vec.Length; i++) { folded[i % dim] += vec[i]; }
            return folded;
        }
        return ProcrustesCompassAligner.ProjectOrthogonalDeterministic(vec, dim);
    }

    public static List<StablePattern> ExtractAndMergePatterns(ResonanceArena arena, List<int> activeFrontier)
    {
        if (activeFrontier.Count < 2) { return []; }
        var activeSet = activeFrontier.ToHashSet();
        var visited = new HashSet<int>();
        var discovered = new List<StablePattern>();
        foreach (var seed in activeFrontier)
        {
            if (!visited.Add(seed)) { continue; }
            var component = CollectConnectedComponent(arena, seed, activeSet, visited);
            if (component.Count < 2) { continue; }
            var ids = component.Select(i => arena._meta[i].Id).OrderBy(static s => s, StringComparer.Ordinal).ToArray();
            discovered.Add(MergeOrRegisterPattern(arena, ids, component.Average(i => arena._nodes[i].Activation),
                ComputeComponentCohesion(arena, component), component.Max(i => (int)arena._meta[i].HierarchyLevel)));
        }
        return discovered;
    }

    private static List<int> CollectConnectedComponent(ResonanceArena arena, int seed, HashSet<int> activeSet, HashSet<int> visited)
    {
        var component = new List<int> { seed };
        var queue = new Queue<int>();
        queue.Enqueue(seed);
        while (queue.Count > 0)
        {
            HebbianPlasticity.ForEachEdge(arena, queue.Dequeue(), edge =>
            {
                if (edge.Weight >= 0.08f && activeSet.Contains(edge.TargetIndex) && visited.Add(edge.TargetIndex))
                {
                    component.Add(edge.TargetIndex);
                    queue.Enqueue(edge.TargetIndex);
                }
            });
        }
        return component;
    }

    private static float ComputeComponentCohesion(ResonanceArena arena, List<int> component)
    {
        var set = component.ToHashSet();
        var weightSum = 0f;
        var pairs = 0;
        foreach (var u in component)
        {
            HebbianPlasticity.ForEachEdge(arena, u, edge =>
            {
                if (edge.Weight > 0f && set.Contains(edge.TargetIndex)) { weightSum += edge.Weight; pairs++; }
            });
        }
        return pairs == 0 ? 0f : weightSum / pairs;
    }

    private static StablePattern MergeOrRegisterPattern(ResonanceArena arena, string[] orderedIds, float meanActivation, float cohesion, int level)
    {
        for (var i = 0; i < arena._consolidatedPatterns.Count; i++)
        {
            var existing = arena._consolidatedPatterns[i];
            if (ComputeOverlapRatio(existing.KnotIds, orderedIds) >= arena.Parameters.PatternMergeOverlap)
            {
                var union = existing.KnotIds.Union(orderedIds, StringComparer.Ordinal).OrderBy(static s => s, StringComparer.Ordinal).ToArray();
                var merged = new StablePattern(existing.PatternId, union, (existing.MeanActivation + meanActivation) * 0.5f,
                    Math.Max(existing.InternalCohesion, cohesion), Math.Max(existing.HierarchyLevel, level));
                arena._consolidatedPatterns[i] = merged;
                return merged;
            }
        }
        var created = new StablePattern($"pat-{arena._consolidatedPatterns.Count + 1:D4}", orderedIds, meanActivation, cohesion, level);
        arena._consolidatedPatterns.Add(created);
        return created;
    }

    private static float ComputeOverlapRatio(IReadOnlyList<string> a, string[] b)
    {
        if (a.Count == 0 || b.Length == 0) { return 0f; }
        var setA = a.ToHashSet(StringComparer.Ordinal);
        return (float)b.Count(setA.Contains) / Math.Min(a.Count, b.Length);
    }
}
