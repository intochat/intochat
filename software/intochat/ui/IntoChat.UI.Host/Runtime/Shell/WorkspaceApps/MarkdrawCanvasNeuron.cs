using IntoChat.UI.Host.Contracts.WorkspaceApps;
using Orleans;

namespace IntoChat.Apps.WorkspaceApps;

[GrainType("markdraw.canvas")]
public sealed class MarkdrawCanvasNeuron : Grain, IMarkdrawCanvas
{
    private readonly Dictionary<string, MarkdrawNode> _nodes = new(StringComparer.Ordinal);
    private readonly List<MarkdrawEdge> _edges = [];
    private int _revision;

    public Task<MarkdrawSnapshot> GetSnapshot(CancellationToken ct = default)
        => Task.FromResult(BuildSnapshot());

    public Task<MarkdrawSnapshot> UpsertNode(MarkdrawNode node, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(node.Id);
        _nodes[node.Id] = node;
        _revision++;
        return Task.FromResult(BuildSnapshot());
    }

    public Task<MarkdrawSnapshot> RemoveNode(string nodeId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        if (_nodes.Remove(nodeId))
        {
            _edges.RemoveAll(e => e.FromId == nodeId || e.ToId == nodeId);
            _revision++;
        }

        return Task.FromResult(BuildSnapshot());
    }

    public Task<MarkdrawSnapshot> Connect(string fromId, string toId, string? label = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fromId);
        ArgumentException.ThrowIfNullOrWhiteSpace(toId);
        var edgeId = $"{fromId}->{toId}";
        _edges.RemoveAll(e => e.Id == edgeId);
        _edges.Add(new MarkdrawEdge(edgeId, fromId, toId, label));
        _revision++;
        return Task.FromResult(BuildSnapshot());
    }

    public Task<MarkdrawSnapshot> Clear(CancellationToken ct = default)
    {
        _nodes.Clear();
        _edges.Clear();
        _revision++;
        return Task.FromResult(BuildSnapshot());
    }

    private MarkdrawSnapshot BuildSnapshot()
        => new(_revision, _nodes.Values.OrderBy(static n => n.Id, StringComparer.Ordinal).ToArray(), [.. _edges]);
}
