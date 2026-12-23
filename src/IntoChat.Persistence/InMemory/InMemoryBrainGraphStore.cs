using System.Collections.Concurrent;
using System.Diagnostics;
using IntoChat.State;

namespace IntoChat.Modules.Infrastructure.Storage;

public sealed class InMemoryBrainGraphStore : IBrainGraphStore
{
    private readonly ConcurrentDictionary<(string Brain, string NodeId), GraphNodeRecord> _nodes = new();
    private readonly ConcurrentDictionary<(string Brain, string From, string Rel, string To), GraphEdgeRecord> _edges = new();

    public ValueTask UpsertGraphBatchAsync(
        BrainId brain, IReadOnlyList<GraphNodeRecord> nodes, IReadOnlyList<GraphEdgeRecord> edges, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ct.ThrowIfCancellationRequested();
        var brainKey = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
        foreach (var node in nodes) { _nodes[(brainKey, node.NodeId)] = node; }
        foreach (var edge in edges)
        {
            var rel = string.IsNullOrWhiteSpace(edge.RelationshipType) ? "RESONATES_WITH" : edge.RelationshipType;
            _edges[(brainKey, edge.FromNodeId, rel, edge.ToNodeId)] = edge;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<GraphQueryRows> QueryAsync(
        BrainId brain, string query, IReadOnlyDictionary<string, object?>? parameters, GraphQueryLimits limits, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentNullException.ThrowIfNull(limits);
        ct.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();
        var brainKey = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
        var rows = _edges
            .Where(kv => string.Equals(kv.Key.Brain, brainKey, StringComparison.Ordinal))
            .OrderByDescending(static kv => kv.Value.UpdatedAtUnixMs)
            .Take(Math.Clamp(limits.MaxRows, 1, 1024))
            .Select(static kv => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["fromId"] = kv.Value.FromNodeId,
                ["toId"] = kv.Value.ToNodeId,
                ["relType"] = kv.Value.RelationshipType,
                ["weight"] = (double)kv.Value.Weight,
                ["updatedUnixMs"] = kv.Value.UpdatedAtUnixMs,
            })
            .ToArray();
        return ValueTask.FromResult(new GraphQueryRows(["fromId", "toId", "relType", "weight", "updatedUnixMs"], rows, sw.Elapsed.TotalMilliseconds));
    }

    public ValueTask<IReadOnlyList<GraphEdgeRecord>> LoadWorkingEdgesAsync(BrainId brain, int maxEdges, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (maxEdges <= 0) { return ValueTask.FromResult<IReadOnlyList<GraphEdgeRecord>>([]); }
        var brainKey = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
        IReadOnlyList<GraphEdgeRecord> list = [.. _edges
            .Where(kv => string.Equals(kv.Key.Brain, brainKey, StringComparison.Ordinal))
            .OrderByDescending(static kv => kv.Value.UpdatedAtUnixMs)
            .Take(maxEdges)
            .Select(static kv => kv.Value)];
        return ValueTask.FromResult(list);
    }

    public ValueTask<IReadOnlyList<GraphEdgeRecord>> TraverseKHopAsync(
        BrainId brain, string seedNodeId, int maxHops, int maxRows, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var brainKey = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
        var all = _edges.Where(kv => string.Equals(kv.Key.Brain, brainKey, StringComparison.Ordinal)).Select(static kv => kv.Value).ToArray();
        var visitedNodes = new HashSet<string>(StringComparer.Ordinal) { seedNodeId };
        var result = new List<GraphEdgeRecord>();
        var frontier = new List<string> { seedNodeId };
        for (var hop = 0; hop < maxHops && frontier.Count > 0 && result.Count < maxRows; hop++)
        {
            var next = new List<string>();
            foreach (var edge in all.Where(e => frontier.Contains(e.FromNodeId, StringComparer.Ordinal)))
            {
                if (result.Count < maxRows && !result.Contains(edge)) { result.Add(edge); }
                if (visitedNodes.Add(edge.ToNodeId)) { next.Add(edge.ToNodeId); }
            }
            frontier = next;
        }
        return ValueTask.FromResult<IReadOnlyList<GraphEdgeRecord>>(result);
    }
}
