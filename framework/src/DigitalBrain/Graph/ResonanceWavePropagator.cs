using System.Runtime.CompilerServices;

namespace DigitalBrain.Graph;

internal static class ResonanceWavePropagator
{
    public static ResonanceWaveResult Propagate(
        ResonanceArena arena, IReadOnlyList<(string NodeId, float SeedActivation)> seeds, bool learnHebbian, bool computeFractalDimension)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        var currentTick = (int)Math.Min(++arena._tick, int.MaxValue);
        if (arena._nodeCount == 0 && seeds.Count == 0) { return new ResonanceWaveResult(arena._tick, [], [], 0, 0, 0); }
        var maxAllowedActive = ComputeSparseCap(arena._nodeCount, arena.Parameters);
        var frontier = InitializeFrontier(arena, seeds, maxAllowedActive);
        maxAllowedActive = ComputeSparseCap(arena._nodeCount, arena.Parameters);
        TrimFrontierToTopK(arena, frontier, maxAllowedActive);
        var hops = RunWaveHops(arena, frontier, currentTick, maxAllowedActive, learnHebbian);
        if (learnHebbian)
        {
            HebbianPlasticity.HebbUpdate(arena, frontier, currentTick);
            if (arena._deltaEdgeTotal >= arena.Parameters.DeltaCompactionThreshold) { HebbianPlasticity.CompactCsr(arena, false); }
        }
        return BuildResult(arena, frontier, hops, computeFractalDimension);
    }

    private static List<int> InitializeFrontier(
        ResonanceArena arena, IReadOnlyList<(string NodeId, float SeedActivation)> seeds, int maxAllowedActive)
    {
        foreach (var (id, act) in seeds) { if (act > 0f && !string.IsNullOrWhiteSpace(id)) { _ = arena.EnsureNode(id); } }
        for (var i = 0; i < arena._nodeCount; i++) { arena._nodes[i].Activation = 0f; }
        var frontier = new List<int>(Math.Min(seeds.Count, maxAllowedActive));
        foreach (var (id, act) in seeds)
        {
            if (act <= 0f || string.IsNullOrWhiteSpace(id)) { continue; }
            var idx = arena._indexById[id];
            var clamped = Math.Clamp(act + arena._nodes[idx].BaselineBias, 0f, 1f);
            if (clamped >= arena.Parameters.ActivationThreshold)
            {
                if (arena._nodes[idx].Activation == 0f) { frontier.Add(idx); }
                arena._nodes[idx].Activation = Math.Max(arena._nodes[idx].Activation, clamped);
            }
        }
        return frontier;
    }

    private static int RunWaveHops(ResonanceArena arena, List<int> frontier, int currentTick, int maxAllowedActive, bool learnHebbian)
    {
        var touched = new List<int>(Math.Max(16, maxAllowedActive * 2));
        var globalInhibitors = new List<(int TargetIndex, float Penalty)>();
        var prevTopSet = new HashSet<int>(frontier);
        var decayKeep = Math.Clamp(1f - arena.Parameters.PassiveDecayRate, 0.5f, 1f);
        var hops = 0;
        for (var hop = 0; hop < arena.Parameters.MaxHops && frontier.Count > 0; hop++)
        {
            hops = hop + 1;
            StepWaveHop(arena, frontier, touched, globalInhibitors, currentTick, decayKeep, maxAllowedActive, learnHebbian);
            if (hop >= 1 && frontier.Count == prevTopSet.Count && frontier.All(prevTopSet.Contains)
                && (frontier.Count > 0 ? frontier.Min(idx => arena._nodes[idx].Activation) : 0f) >= 0.78f)
            {
                break;
            }
            prevTopSet.Clear();
            foreach (var f in frontier) { prevTopSet.Add(f); }
        }
        return hops;
    }

    private static void StepWaveHop(
        ResonanceArena arena, List<int> frontier, List<int> touched, List<(int TargetIndex, float Penalty)> globalInhibitors,
        int currentTick, float decayKeep, int maxAllowedActive, bool learnHebbian)
    {
        touched.Clear();
        globalInhibitors.Clear();
        Array.Clear(arena._inTouched, 0, arena._nodeCount);
        Array.Clear(arena._nextScratch, 0, arena._nodeCount);
        foreach (var u in frontier)
        {
            var uAct = arena._nodes[u].Activation;
            arena._nextScratch[u] += uAct * 0.72f;
            MarkTouched(arena, u, touched);
            PropagateNodeRow(arena, u, uAct, currentTick, decayKeep, learnHebbian, touched, globalInhibitors);
        }
        foreach (var (inhTarget, penalty) in globalInhibitors)
        {
            if (penalty <= -0.15f) { arena._nextScratch[inhTarget] = Math.Min(arena._nextScratch[inhTarget], penalty); }
        }
        UpdateFrontierActivations(arena, frontier, touched, maxAllowedActive);
    }

    private static void UpdateFrontierActivations(ResonanceArena arena, List<int> frontier, List<int> touched, int maxAllowedActive)
    {
        frontier.Clear();
        for (var i = 0; i < arena._nodeCount; i++) { arena._nodes[i].Activation = 0f; }
        foreach (var v in touched)
        {
            var raw = arena._nextScratch[v] + arena._nodes[v].BaselineBias;
            var squashed = raw <= 0f ? 0f : MathF.Min(1f, raw / (0.65f + 0.35f * raw));
            if (squashed >= arena.Parameters.ActivationThreshold)
            {
                arena._nodes[v].Activation = squashed;
                frontier.Add(v);
            }
        }
        TrimFrontierToTopK(arena, frontier, maxAllowedActive);
        Array.Clear(arena._activeMask, 0, arena._nodeCount);
        foreach (var keep in frontier) { arena._activeMask[keep] = true; }
        for (var i = 0; i < arena._nodeCount; i++) { if (!arena._activeMask[i]) { arena._nodes[i].Activation = 0f; } }
    }

    private static void PropagateNodeRow(
        ResonanceArena arena, int u, float uAct, int currentTick, float decayKeep, bool learnHebbian,
        List<int> touched, List<(int TargetIndex, float Penalty)> globalInhibitors)
    {
        var deltaList = arena._deltaEdges[u];
        var outDegree = arena._nodes[u].StaticEdgeCount + (deltaList?.Count ?? 0);
        var degreeScale = outDegree <= 12 ? 1f : 1f / MathF.Sqrt(outDegree / 12f);
        if (learnHebbian) { HebbianPlasticity.DecayRow(arena, u, currentTick, decayKeep); }
        HebbianPlasticity.ForEachEdge(arena, u, edge =>
        {
            if (MathF.Abs(edge.Weight) < 1e-5f) { return; }
            var isInh = edge.Weight < 0f;
            var signal = isInh ? uAct * edge.Weight : uAct * edge.Weight * degreeScale;
            arena._nextScratch[edge.TargetIndex] += signal;
            if (isInh) { globalInhibitors.Add((edge.TargetIndex, signal)); }
            MarkTouched(arena, edge.TargetIndex, touched);
        });
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MarkTouched(ResonanceArena arena, int v, List<int> touched)
    {
        if (!arena._inTouched[v]) { arena._inTouched[v] = true; touched.Add(v); }
    }

    private static ResonanceWaveResult BuildResult(ResonanceArena arena, List<int> frontier, int hops, bool computeFractalDimension)
    {
        var activeList = frontier.OrderByDescending(i => arena._nodes[i].Activation).Select(i => (arena._meta[i].Id, arena._nodes[i].Activation)).ToArray();
        var wavePatterns = PatternConsolidator.ExtractAndMergePatterns(arena, frontier);
        var activeRatio = arena._nodeCount == 0 ? 0.0 : (double)activeList.Length / arena._nodeCount;
        var fractalDim = !computeFractalDimension ? 0.0
            : (arena._nodeCount <= 512 ? arena.ComputeBoxCountingFractalDimension() : arena.EstimateSampledFractalDimension());
        return new ResonanceWaveResult(arena._tick, activeList, wavePatterns, activeRatio, fractalDim, hops);
    }

    private static int ComputeSparseCap(int totalNodes, ResonanceParameters p)
        => totalNodes <= p.MinFrontierFloor
            ? Math.Max(1, totalNodes)
            : Math.Clamp(Math.Max(p.MinFrontierFloor, (int)Math.Ceiling(totalNodes * p.MaxActiveFrontierRatio)), 1, totalNodes);

    private static void TrimFrontierToTopK(ResonanceArena arena, List<int> frontier, int maxAllowed)
    {
        if (frontier.Count <= maxAllowed) { return; }
        frontier.Sort((a, b) => arena._nodes[b].Activation.CompareTo(arena._nodes[a].Activation));
        frontier.RemoveRange(maxAllowed, frontier.Count - maxAllowed);
    }
}
