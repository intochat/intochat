namespace DigitalBrain.Graph;

public sealed class GraphSink
{
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    internal List<(string Id, GraphNodeKind Kind, string Label)> Nodes { get; } = [];

    internal List<(int From, int To, GraphEdgeKind Kind, float Weight)> Edges { get; } = [];

    public int Node(string id, GraphNodeKind kind, string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (_index.TryGetValue(id, out var index)) { return index; }
        index = Nodes.Count;
        _index[id] = index;
        Nodes.Add((id, kind, label ?? id));
        return index;
    }

    public int IndexOf(string id) => _index.TryGetValue(id, out var index) ? index : -1;

    public void Edge(int from, int to, GraphEdgeKind kind, float weight = 1f)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(from, Nodes.Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(to, Nodes.Count);
        Edges.Add((from, to, kind, weight));
    }
}
