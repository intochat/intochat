using System.Runtime.CompilerServices;

namespace DigitalBrain.Graph;

internal static class HebbianPlasticity
{
    public static void ForEachEdge(ResonanceArena arena, int u, Action<SynapticEdge> visitor)
    {
        int start = arena._nodes[u].StaticEdgeStart, end = start + arena._nodes[u].StaticEdgeCount;
        for (var e = start; e < end; e++) { visitor(arena._csrEdges[e]); }
        var dList = arena._deltaEdges[u];
        if (dList is null) { return; }
        for (var d = 0; d < dList.Count; d++) { visitor(dList[d]); }
    }

    public static float GetEdgeWeightByIndex(ResonanceArena arena, int u, int v)
    {
        int start = arena._nodes[u].StaticEdgeStart, end = start + arena._nodes[u].StaticEdgeCount;
        for (var i = start; i < end; i++) { if (arena._csrEdges[i].TargetIndex == v) { return arena._csrEdges[i].Weight; } }
        var dList = arena._deltaEdges[u];
        if (dList is null) { return 0f; }
        for (var i = 0; i < dList.Count; i++) { if (dList[i].TargetIndex == v) { return dList[i].Weight; } }
        return 0f;
    }

    public static void HebbUpdate(ResonanceArena arena, IReadOnlyList<int> activeIndices, long currentTick)
    {
        ArgumentNullException.ThrowIfNull(activeIndices);
        var tick32 = (int)Math.Clamp(currentTick, 0, int.MaxValue);
        var decayKeep = Math.Clamp(1f - arena.Parameters.PassiveDecayRate, 0.5f, 1f);
        for (var i = 0; i < activeIndices.Count; i++)
        {
            var u = activeIndices[i];
            var aU = arena._nodes[u].Activation;
            if (aU < arena.Parameters.ActivationThreshold) { continue; }
            DecayRow(arena, u, tick32, decayKeep);
            for (var j = 0; j < activeIndices.Count; j++)
            {
                if (i == j) { continue; }
                var v = activeIndices[j];
                var aV = arena._nodes[v].Activation;
                if (aV >= arena.Parameters.ActivationThreshold) { StrengthenCoActivatedEdge(arena, u, v, aU, aV, tick32); }
            }
            EnforceRowExcitatoryBudget(arena, u);
        }
    }

    public static void DecayRow(ResonanceArena arena, int u, int currentTick, float decayKeep)
    {
        int start = arena._nodes[u].StaticEdgeStart, end = start + arena._nodes[u].StaticEdgeCount;
        for (var e = start; e < end; e++)
        {
            ref var edge = ref arena._csrEdges[e];
            if (edge.Weight > 0f && edge.LastUpdatedTick < currentTick)
            {
                edge.Weight *= FastPow(decayKeep, currentTick - edge.LastUpdatedTick);
                edge.LastUpdatedTick = currentTick;
                if (edge.Weight < 0.005f) { edge.Weight = 0f; }
            }
        }
        var dList = arena._deltaEdges[u];
        if (dList is null) { return; }
        for (var d = dList.Count - 1; d >= 0; d--)
        {
            var edge = dList[d];
            if (edge.Weight <= 0f || edge.LastUpdatedTick >= currentTick) { continue; }
            edge.Weight *= FastPow(decayKeep, currentTick - edge.LastUpdatedTick);
            edge.LastUpdatedTick = currentTick;
            if (edge.Weight < 0.005f) { dList.RemoveAt(d); arena._deltaEdgeTotal--; }
            else { dList[d] = edge; }
        }
    }

    public static void UpsertDirectedEdge(ResonanceArena arena, int u, int v, float weight)
    {
        if (u == v) { return; }
        var tick32 = (int)Math.Clamp(arena._tick, 0, int.MaxValue);
        int start = arena._nodes[u].StaticEdgeStart, end = start + arena._nodes[u].StaticEdgeCount;
        for (var i = start; i < end; i++)
        {
            if (arena._csrEdges[i].TargetIndex == v) { arena._csrEdges[i].Weight = weight; arena._csrEdges[i].LastUpdatedTick = tick32; return; }
        }
        var list = arena._deltaEdges[u] ??= [];
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].TargetIndex != v) { continue; }
            var existing = list[i];
            existing.Weight = weight;
            existing.LastUpdatedTick = tick32;
            list[i] = existing;
            return;
        }
        list.Add(new SynapticEdge { TargetIndex = v, Weight = weight, CoActivationCount = 0, LastUpdatedTick = tick32 });
        arena._deltaEdgeTotal++;
    }

    private static void StrengthenCoActivatedEdge(ResonanceArena arena, int u, int v, float aU, float aV, int tick)
    {
        if (TryStrengthenCsrEdge(arena, u, v, aU, aV, tick) || TryStrengthenDeltaEdge(arena, u, v, aU, aV, tick)) { return; }
        var initialWeight = Math.Min(arena.Parameters.MaxEdgeWeight, arena.Parameters.HebbianLearningRate * aU * aV);
        if (initialWeight < 0.01f) { return; }
        var list = arena._deltaEdges[u] ??= [];
        list.Add(new SynapticEdge { TargetIndex = v, Weight = initialWeight, CoActivationCount = 1, LastUpdatedTick = tick });
        arena._deltaEdgeTotal++;
    }

    private static bool TryStrengthenCsrEdge(ResonanceArena arena, int u, int v, float aU, float aV, int tick)
    {
        int start = arena._nodes[u].StaticEdgeStart, end = start + arena._nodes[u].StaticEdgeCount;
        for (var i = start; i < end; i++)
        {
            if (arena._csrEdges[i].TargetIndex != v) { continue; }
            ref var edge = ref arena._csrEdges[i];
            if (edge.Weight < 0f) { return true; }
            var headroom = Math.Max(0f, arena.Parameters.MaxEdgeWeight - edge.Weight);
            edge.Weight = Math.Min(arena.Parameters.MaxEdgeWeight, edge.Weight + (arena.Parameters.HebbianLearningRate * aU * aV * headroom));
            edge.CoActivationCount++;
            edge.LastUpdatedTick = tick;
            return true;
        }
        return false;
    }

    private static bool TryStrengthenDeltaEdge(ResonanceArena arena, int u, int v, float aU, float aV, int tick)
    {
        var list = arena._deltaEdges[u];
        if (list is null) { return false; }
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].TargetIndex != v) { continue; }
            var edge = list[i];
            if (edge.Weight < 0f) { return true; }
            var headroom = Math.Max(0f, arena.Parameters.MaxEdgeWeight - edge.Weight);
            edge.Weight = Math.Min(arena.Parameters.MaxEdgeWeight, edge.Weight + (arena.Parameters.HebbianLearningRate * aU * aV * headroom));
            edge.CoActivationCount++;
            edge.LastUpdatedTick = tick;
            list[i] = edge;
            return true;
        }
        return false;
    }

    public static void EnforceRowExcitatoryBudget(ResonanceArena arena, int u)
    {
        var sum = 0f;
        ForEachEdge(arena, u, edge => { if (edge.Weight > 0f) { sum += edge.Weight; } });
        if (sum <= arena.Parameters.RowExcitatoryBudget || sum <= 1e-6f) { return; }
        var scale = arena.Parameters.RowExcitatoryBudget / sum;
        int start = arena._nodes[u].StaticEdgeStart, end = start + arena._nodes[u].StaticEdgeCount;
        for (var i = start; i < end; i++) { if (arena._csrEdges[i].Weight > 0f) { arena._csrEdges[i].Weight *= scale; } }
        var dList = arena._deltaEdges[u];
        if (dList is null) { return; }
        for (var i = 0; i < dList.Count; i++)
        {
            var e = dList[i];
            if (e.Weight > 0f) { e.Weight *= scale; dList[i] = e; }
        }
    }

    public static int CompactCsr(ResonanceArena arena, bool materializeDecay)
    {
        var tick32 = (int)Math.Clamp(arena._tick, 0, int.MaxValue);
        var decayKeep = Math.Clamp(1f - arena.Parameters.PassiveDecayRate, 0.5f, 1f);
        int pruned = 0, totalSurviving = 0;
        for (var u = 0; u < arena._nodeCount; u++)
        {
            if (materializeDecay) { DecayRow(arena, u, tick32, decayKeep); }
            EnforceRowExcitatoryBudget(arena, u);
            ForEachEdge(arena, u, edge => { if (ShouldRetainEdge(edge)) { totalSurviving++; } else { pruned++; } });
        }
        RebuildCompactCsr(arena, totalSurviving);
        return pruned;
    }

    private static void RebuildCompactCsr(ResonanceArena arena, int totalSurviving)
    {
        var nextCsr = totalSurviving == 0 ? [] : new SynapticEdge[totalSurviving];
        var cursor = 0;
        for (var u = 0; u < arena._nodeCount; u++)
        {
            var rowStart = cursor;
            ForEachEdge(arena, u, edge => { if (ShouldRetainEdge(edge)) { nextCsr[cursor++] = edge; } });
            arena._deltaEdges[u] = null;
            arena._nodes[u].StaticEdgeStart = rowStart;
            arena._nodes[u].StaticEdgeCount = cursor - rowStart;
        }
        arena._csrEdges = nextCsr;
        arena._csrEdgeCount = cursor;
        arena._deltaEdgeTotal = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float FastPow(float b, int exp) => exp <= 0 ? 1f : MathF.Pow(b, exp);

    private static bool ShouldRetainEdge(SynapticEdge edge) => edge.Weight < -0.01f || edge.Weight >= 0.005f;
}
