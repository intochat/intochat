namespace DigitalBrain.Graph;

internal static class PageRank
{
    public static float[] Compute(GraphSnapshot g, float[]? teleport = null, float damping = 0.85f, int iterations = 20)
    {
        var n = g.NodeCount;
        if (n == 0) { return []; }
        var tele = BuildTeleport(n, teleport);
        var rank = (float[])tele.Clone();
        var outWeight = ComputeOutWeights(g, n);
        var next = new float[n];
        for (var it = 0; it < iterations; it++)
        {
            StepRank(g, rank, outWeight, tele, damping, next);
            (rank, next) = (next, rank);
        }
        return rank;
    }

    private static float[] BuildTeleport(int n, float[]? teleport)
    {
        var tele = new float[n];
        var sum = 0f;
        if (teleport is not null) { for (var i = 0; i < n; i++) { tele[i] = Math.Max(0f, teleport[i]); sum += tele[i]; } }
        if (sum <= 0f) { Array.Fill(tele, 1f / n); }
        else { for (var i = 0; i < n; i++) { tele[i] /= sum; } }
        return tele;
    }

    private static float[] ComputeOutWeights(GraphSnapshot g, int n)
    {
        var outWeight = new float[n];
        for (var from = 0; from < n; from++) { for (var e = g.RowStart[from]; e < g.RowStart[from + 1]; e++) { outWeight[from] += g.Weights[e]; } }
        return outWeight;
    }

    private static void StepRank(GraphSnapshot g, float[] rank, float[] outWeight, float[] tele, float damping, float[] next)
    {
        Array.Clear(next);
        var dangling = 0f;
        for (var from = 0; from < g.NodeCount; from++)
        {
            if (outWeight[from] <= 0f) { dangling += rank[from]; continue; }
            var share = rank[from] / outWeight[from];
            for (var e = g.RowStart[from]; e < g.RowStart[from + 1]; e++) { next[g.Col[e]] += share * g.Weights[e]; }
        }
        for (var i = 0; i < g.NodeCount; i++) { next[i] = damping * (next[i] + dangling * tele[i]) + (1f - damping) * tele[i]; }
    }
}

internal static class Walks
{
    public static int[] Hops(GraphSnapshot g, int start, int hops)
    {
        var (inStart, inSource, _) = Csr.Reverse(g);
        var distance = new int[g.NodeCount];
        Array.Fill(distance, -1);
        var queue = new Queue<int>();
        distance[start] = 0;
        queue.Enqueue(start);
        var result = new List<int> { start };
        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            if (distance[v] >= hops) { continue; }
            for (var e = g.RowStart[v]; e < g.RowStart[v + 1]; e++) { Visit(g.Col[e], v); }
            for (var e = inStart[v]; e < inStart[v + 1]; e++) { Visit(inSource[e], v); }
        }
        return [.. result];

        void Visit(int w, int v)
        {
            if (distance[w] >= 0) { return; }
            distance[w] = distance[v] + 1;
            queue.Enqueue(w);
            result.Add(w);
        }
    }

    public static GraphPath? Shortest(GraphSnapshot g, int from, int to, int maxHops)
    {
        if (from == to) { return new GraphPath([g.Ids[from]], []); }
        var (inStart, inSource, inEdge) = Csr.Reverse(g);
        var previous = new int[g.NodeCount];
        var via = new int[g.NodeCount];
        var distance = new int[g.NodeCount];
        Array.Fill(previous, -1);
        Array.Fill(distance, -1);
        var queue = new Queue<int>();
        distance[from] = 0;
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            if (distance[v] >= maxHops) { continue; }
            for (var e = g.RowStart[v]; e < g.RowStart[v + 1]; e++) { if (TryReach(g.Col[e], v, e, to, distance, previous, via, queue)) { return TracePath(g, to, previous, via); } }
            for (var e = inStart[v]; e < inStart[v + 1]; e++) { if (TryReach(inSource[e], v, inEdge[e], to, distance, previous, via, queue)) { return TracePath(g, to, previous, via); } }
        }
        return null;
    }

    private static bool TryReach(int w, int v, int edge, int to, int[] distance, int[] previous, int[] via, Queue<int> queue)
    {
        if (distance[w] >= 0) { return false; }
        distance[w] = distance[v] + 1;
        previous[w] = v;
        via[w] = edge;
        queue.Enqueue(w);
        return w == to;
    }

    private static GraphPath TracePath(GraphSnapshot g, int to, int[] previous, int[] via)
    {
        var nodes = new List<string>();
        var edges = new List<GraphEdgeKind>();
        for (var v = to; v != -1; v = previous[v]) { nodes.Add(g.Ids[v]); if (previous[v] != -1) { edges.Add(g.EdgeKinds[via[v]]); } }
        nodes.Reverse();
        edges.Reverse();
        return new GraphPath([.. nodes], [.. edges]);
    }
}
