using IntoChat.OS.Kernel.Platform.Proto;
using QuikGraph;
using QuikGraph.Predicates;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

internal sealed class BrainVertex(BrainNodeProto proto) : IEquatable<BrainVertex>
{
    public string Id { get; } = proto.Id;

    public BrainNodeProto Proto { get; set; } = proto;

    public bool Equals(BrainVertex? other) => other is not null && string.Equals(Id, other.Id, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is BrainVertex other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Id);
}

internal sealed class BrainEdge(BrainVertex source, BrainVertex target, BrainEdgeProto proto) : IEdge<BrainVertex>
{
    public BrainVertex Source { get; } = source;

    public BrainVertex Target { get; } = target;

    public BrainEdgeProto Proto { get; } = proto;
}

/// <summary>
/// Mutable 3-tier brain topology backed by <see cref="BidirectionalGraph{TVertex,TEdge}"/> with
/// <c>O(1)</c> contract indexing, deduplicated edge IDs, and tier-filtered snapshot projection.
/// </summary>
internal sealed class BrainTopologyGraph(HashSet<string>? recentlyActive)
{
    private readonly BidirectionalGraph<BrainVertex, BrainEdge> _graph = new(allowParallelEdges: true);
    private readonly Dictionary<string, BrainVertex> _vertices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BrainEdge> _edges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _tier1ByContract = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _recentlyActive = recentlyActive ?? new(StringComparer.Ordinal);

    public bool HasNode(string id) => _vertices.ContainsKey(id);

    public bool IsRecentlyActive(string id) => _recentlyActive.Contains(id);

    public void UpsertNode(
        string id,
        string label,
        string kind,
        int tier,
        string lobeId,
        string contractOrType,
        double weight,
        bool active,
        string knotModality = "",
        bool isStablePattern = false)
    {
        var proto = new BrainNodeProto
        {
            Id = id,
            Label = label,
            Kind = kind,
            Tier = tier,
            LobeId = lobeId,
            ContractOrType = contractOrType,
            Weight = weight,
            Active = active,
            KnotModality = knotModality ?? string.Empty,
            IsStablePattern = isStablePattern,
        };

        if (_vertices.TryGetValue(id, out var existing))
        {
            existing.Proto = proto;
        }
        else
        {
            var vertex = new BrainVertex(proto);
            _vertices[id] = vertex;
            _ = _graph.AddVertex(vertex);
        }

        if (tier == 1 && !string.IsNullOrWhiteSpace(contractOrType))
        {
            _ = _tier1ByContract.TryAdd(contractOrType, id);
            var shortName = BrainActivityHub.ShortContractName(contractOrType);
            if (!string.IsNullOrWhiteSpace(shortName))
            {
                _ = _tier1ByContract.TryAdd(shortName, id);
            }
        }
    }

    public void UpsertEdge(string id, string sourceId, string targetId, string kind, string label, double weight = 1.0)
    {
        if (!_vertices.TryGetValue(sourceId, out var source) || !_vertices.TryGetValue(targetId, out var target))
        {
            return;
        }

        if (_edges.TryGetValue(id, out var prior))
        {
            _ = _graph.RemoveEdge(prior);
        }

        var edge = new BrainEdge(source, target, new BrainEdgeProto
        {
            Id = id,
            SourceId = sourceId,
            TargetId = targetId,
            Kind = kind,
            Label = label,
            Weight = weight,
        });
        _edges[id] = edge;
        _ = _graph.AddEdge(edge);
    }

    public string? FindNodeByContract(string fullContract, string shortName)
        => _tier1ByContract.TryGetValue(fullContract, out var id)
            || _tier1ByContract.TryGetValue(shortName, out id)
            ? id
            : null;

    public void PropagateLobeActivity()
    {
        foreach (var vertex in _graph.Vertices)
        {
            if (vertex.Proto.Tier > 0
                && vertex.Proto.Active
                && !string.IsNullOrEmpty(vertex.Proto.LobeId)
                && _vertices.TryGetValue(vertex.Proto.LobeId, out var lobe))
            {
                lobe.Proto.Active = true;
            }
        }
    }

    public BrainGraphSnapshotProto BuildSnapshot(long serverTimeMs, int maxTier = 2)
    {
        var view = new FilteredVertexListGraph<BrainVertex, BrainEdge, BidirectionalGraph<BrainVertex, BrainEdge>>(
            _graph,
            v => v.Proto.Tier <= maxTier,
            static _ => true);

        var snapshot = new BrainGraphSnapshotProto { ServerTimeMs = serverTimeMs };
        foreach (var v in view.Vertices.OrderBy(static v => v.Proto.Tier).ThenBy(static v => v.Id, StringComparer.Ordinal))
        {
            snapshot.Nodes.Add(v.Proto);
        }

        var visibleEdges = new List<BrainEdgeProto>(_edges.Count);
        foreach (var v in view.Vertices)
        {
            foreach (var e in view.OutEdges(v))
            {
                visibleEdges.Add(e.Proto);
            }
        }

        foreach (var e in visibleEdges.OrderBy(static e => e.Id, StringComparer.Ordinal))
        {
            snapshot.Edges.Add(e);
        }

        return snapshot;
    }
}
