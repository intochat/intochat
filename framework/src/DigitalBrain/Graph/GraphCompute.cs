namespace DigitalBrain.Graph;

public static class GraphCompute
{
    public static GraphSnapshot Build(GraphSink sink, long revision = 0)
    {
        ArgumentNullException.ThrowIfNull(sink);
        return Csr.Build(revision, sink);
    }

    public static float[] PageRank(GraphSnapshot graph, float[]? teleport = null, float damping = 0.85f, int iterations = 20)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (teleport is not null && teleport.Length != graph.NodeCount) { throw new ArgumentException("The teleport vector has one weight per node.", nameof(teleport)); }
        return Graph.PageRank.Compute(graph, teleport, damping, iterations);
    }

    public static GraphPath? ShortestPath(GraphSnapshot graph, int from, int to, int maxHops = 3)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(from, graph.NodeCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(to, graph.NodeCount);
        return Walks.Shortest(graph, from, to, Math.Max(1, maxHops));
    }

    public static int[] Neighbourhood(GraphSnapshot graph, int start, int hops)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(start, graph.NodeCount);
        return Walks.Hops(graph, start, Math.Max(0, hops));
    }
}
