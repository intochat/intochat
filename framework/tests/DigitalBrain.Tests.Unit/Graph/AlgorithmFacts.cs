namespace DigitalBrain.Graph.Tests.Unit;

public sealed class AlgorithmFacts
{
    private static GraphSnapshot Graph(int nodes, params (int From, int To)[] edges)
    {
        var sink = new GraphSink();
        for (var i = 0; i < nodes; i++) { sink.Node("n" + i, GraphNodeKind.Neuron, "n" + i); }
        foreach (var (from, to) in edges) { sink.Edge(from, to, GraphEdgeKind.Calls); }
        return Csr.Build(1, sink);
    }

    [Fact]
    public void Csr_reverse_is_memoized_per_snapshot_instance()
    {
        var g = Graph(3, (0, 1), (1, 2), (0, 2));
        var first = Csr.Reverse(g);
        var second = Csr.Reverse(g);
        Assert.Same(first.RowStart, second.RowStart);
        Assert.Same(first.Source, second.Source);
        Assert.Same(first.Edge, second.Edge);
        Assert.Equal([0, 0, 1, 3], first.RowStart);
        Assert.Equal([0, 0, 1], first.Source);

        var next = Csr.Reverse(g with { Revision = g.Revision + 1 });
        Assert.NotSame(first.RowStart, next.RowStart);
        Assert.Equal(first.RowStart, next.RowStart);
        Assert.Equal(first.Source, next.Source);
        Assert.Equal(first.Edge, next.Edge);
    }

    [Fact]
    public void Csr_orders_edges_by_source_and_merges_duplicates()
    {
        var sink = new GraphSink();
        sink.Node("a", GraphNodeKind.Neuron, "a");
        sink.Node("b", GraphNodeKind.Neuron, "b");
        sink.Edge(1, 0, GraphEdgeKind.Subscribes);
        sink.Edge(0, 1, GraphEdgeKind.Calls, 2f);
        sink.Edge(0, 1, GraphEdgeKind.Calls, 3f);
        var g = Csr.Build(1, sink);

        Assert.Equal([0, 1, 2], g.RowStart);
        Assert.Equal([1, 0], g.Col);
        Assert.Equal([5f, 1f], g.Weights);
        Assert.Equal(2, g.EdgeCount);
    }

    [Fact]
    public void PageRank_ranks_the_centre_of_a_star_highest()
    {
        var g = Graph(5, (1, 0), (2, 0), (3, 0), (4, 0));
        var rank = PageRank.Compute(g);

        Assert.Equal(0, Array.IndexOf(rank, rank.Max()));
        Assert.InRange(rank.Sum(), 0.99f, 1.01f);
    }

    [Fact]
    public void Personalized_PageRank_favours_the_seed_and_its_neighbours()
    {
        var g = Graph(6, (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 0));
        var seeds = new float[6];
        seeds[3] = 1f;
        var rank = PageRank.Compute(g, seeds);

        Assert.True(rank[3] > rank[0]);
        Assert.True(rank[4] > rank[1]);
    }

    [Fact]
    public void Shortest_path_goes_against_arrows_and_records_edge_kinds()
    {
        var g = Graph(4, (0, 1), (2, 1), (2, 3));
        var path = Walks.Shortest(g, 0, 3, 5);

        Assert.NotNull(path);
        Assert.Equal(["n0", "n1", "n2", "n3"], path.Nodes);
        Assert.Equal(3, path.Edges.Length);
        Assert.Null(Walks.Shortest(g, 0, 3, 2));
    }

    [Fact]
    public void Hops_returns_the_bounded_neighbourhood()
    {
        var g = Graph(5, (0, 1), (1, 2), (2, 3), (3, 4));

        Assert.Equal([0, 1, 2, 3, 4], Walks.Hops(g, 2, 2).Order());
        Assert.Equal([1, 2, 3], Walks.Hops(g, 2, 1).Order());
    }
}
