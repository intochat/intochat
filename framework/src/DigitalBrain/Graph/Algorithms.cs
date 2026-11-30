namespace DigitalBrain.Graph;

/// <summary>PageRank with a uniform or a personal teleport vector. Dangling mass follows the teleport vector.</summary>
internal static class PageRank
{
    public static float[] Compute(GraphSnapshot g, float[]? teleport = null, float damping = 0.85f, int iterations = 20)
    {
        var n = g.NodeCount;
        var rank = new float[n];
        if (n == 0) { return rank; }
        var tele = new float[n];
        var sum = 0f;
        if (teleport is not null)
        {
            for (var i = 0; i < n; i++) { tele[i] = Math.Max(0f, teleport[i]); sum += tele[i]; }
        }
        if (sum <= 0f) { Array.Fill(tele, 1f / n); }
        else { for (var i = 0; i < n; i++) { tele[i] /= sum; } }
        Array.Copy(tele, rank, n);
        var outWeight = new float[n];
        for (var from = 0; from < n; from++)
        {
            for (var e = g.RowStart[from]; e < g.RowStart[from + 1]; e++) { outWeight[from] += g.Weights[e]; }
        }
        var next = new float[n];
        for (var it = 0; it < iterations; it++)
        {
            Array.Clear(next);
            var dangling = 0f;
            for (var from = 0; from < n; from++)
            {
                if (outWeight[from] <= 0f) { dangling += rank[from]; continue; }
                var share = rank[from] / outWeight[from];
                for (var e = g.RowStart[from]; e < g.RowStart[from + 1]; e++) { next[g.Col[e]] += share * g.Weights[e]; }
            }
            for (var i = 0; i < n; i++) { next[i] = damping * (next[i] + dangling * tele[i]) + (1f - damping) * tele[i]; }
            (rank, next) = (next, rank);
        }
        return rank;
    }
}

/// <summary>Breadth-first walks in either direction.</summary>
internal static class Walks
{
    /// <summary>Every node within <paramref name="hops"/> of <paramref name="start"/>, start included.</summary>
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

    /// <summary>The shortest path from <paramref name="from"/> to <paramref name="to"/> ignoring direction, or null; at most <paramref name="maxHops"/> edges.</summary>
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
            for (var e = g.RowStart[v]; e < g.RowStart[v + 1]; e++)
            {
                if (Reach(g.Col[e], v, e)) { return Trace(); }
            }
            for (var e = inStart[v]; e < inStart[v + 1]; e++)
            {
                if (Reach(inSource[e], v, inEdge[e])) { return Trace(); }
            }
        }
        return null;

        bool Reach(int w, int v, int edge)
        {
            if (distance[w] >= 0) { return false; }
            distance[w] = distance[v] + 1;
            previous[w] = v;
            via[w] = edge;
            queue.Enqueue(w);
            return w == to;
        }

        GraphPath Trace()
        {
            var nodes = new List<string>();
            var edges = new List<GraphEdgeKind>();
            for (var v = to; v != -1; v = previous[v])
            {
                nodes.Add(g.Ids[v]);
                if (previous[v] != -1) { edges.Add(g.EdgeKinds[via[v]]); }
            }
            nodes.Reverse();
            edges.Reverse();
            return new GraphPath([.. nodes], [.. edges]);
        }
    }
}
