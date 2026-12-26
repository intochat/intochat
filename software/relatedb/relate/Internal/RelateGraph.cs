using System.Diagnostics;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Memory;
using Orleans.Runtime;

namespace RelateDb.Software.Relate.Internal;

[GenerateSerializer]
internal sealed class RelateGraphState
{
    [Id(0)] public long MutationCount { get; set; }
    [Id(1)] public Dictionary<string, GraphNodeDto> Nodes { get; set; } = new(StringComparer.Ordinal);
    [Id(2)] public Dictionary<string, GraphEdgeDto> Edges { get; set; } = new(StringComparer.Ordinal);
}

[GrainType(IGraphDatabase.TypeName)]
internal sealed class RelateGraph(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<RelateGraphState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses)
    : Neuron<RelateGraphState>(state, synapses), IGraphDatabase, IMemoryGraph
{
    public Task<GraphQueryResult> QueryReadAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 1000,
        CancellationToken ct = default)
    {
        var start = Stopwatch.GetTimestamp();
        CypherReadOnlyGuard.EnsureReadOnly(cypher);
        _ = parameters;
        var rows = State.Nodes.Values
            .Take(Math.Clamp(maxRows, 1, 10_000))
            .Select(n => new Dictionary<string, string?>(n.Properties, StringComparer.Ordinal) { ["id"] = n.Id })
            .ToArray();
        return Task.FromResult(new GraphQueryResult(["id"], rows, 0, 0, Stopwatch.GetElapsedTime(start).TotalMilliseconds));
    }

    public async Task<GraphQueryResult> MutateAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
    {
        var start = Stopwatch.GetTimestamp();
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        _ = parameters;
        State.MutationCount++;
        await FlushCheckpointAsync(ct);
        await Emit(new GraphMutated(0, 0), ct);
        return new GraphQueryResult([], [], 0, 0, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    public async Task<GraphQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
    {
        var start = Stopwatch.GetTimestamp();
        var id = $"{label}:{keyValue}";
        var props = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [keyProperty] = keyValue?.ToString(),
        };
        if (properties is not null)
        {
            foreach (var (k, v) in properties)
            {
                props[k] = v?.ToString();
            }
        }

        var created = !State.Nodes.ContainsKey(id) ? 1L : 0L;
        State.Nodes[id] = new GraphNodeDto(id, [label], props);
        State.MutationCount++;
        await FlushCheckpointAsync(ct);
        await Emit(new GraphMutated(created, 0), ct);
        return new GraphQueryResult(["id"], [props], created, 0, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    public async Task<GraphQueryResult> UpsertRelationshipAsync(
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
    {
        var start = Stopwatch.GetTimestamp();
        var fromId = $"{fromLabel}:{fromKeyValue}";
        var toId = $"{toLabel}:{toKeyValue}";
        if (!State.Nodes.ContainsKey(fromId))
        {
            State.Nodes[fromId] = new GraphNodeDto(fromId, [fromLabel], new Dictionary<string, string?>(StringComparer.Ordinal) { [fromKeyProperty] = fromKeyValue?.ToString() });
        }

        if (!State.Nodes.ContainsKey(toId))
        {
            State.Nodes[toId] = new GraphNodeDto(toId, [toLabel], new Dictionary<string, string?>(StringComparer.Ordinal) { [toKeyProperty] = toKeyValue?.ToString() });
        }

        var edgeId = $"{fromId}-[{relationshipType}]->{toId}";
        var created = !State.Edges.ContainsKey(edgeId) ? 1L : 0L;
        State.Edges[edgeId] = new GraphEdgeDto(edgeId, relationshipType, fromId, toId);
        State.MutationCount++;
        await FlushCheckpointAsync(ct);
        await Emit(new GraphMutated(0, created), ct);
        return new GraphQueryResult([], [], 0, created, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    public Task<GraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default)
        => Task.FromResult(new GraphSnapshot(
            State.Nodes.Values.Take(Math.Clamp(maxNodes, 1, 10_000)).ToArray(),
            State.Edges.Values.Take(Math.Clamp(maxRelationships, 1, 10_000)).ToArray()));

    public Task FlushCheckpointAsync(CancellationToken ct = default)
        => Store(State);

    public async Task UpsertZettelAsync(ZettelNode node, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        await UpsertNodeAsync("Zettel", "id", node.MemoryId, new Dictionary<string, object?>
        {
            ["title"] = node.Title,
            ["scope"] = node.ScopeKey,
        }, ct);
    }

    public Task LinkSupersedesAsync(string newMemoryId, string oldMemoryId, CancellationToken ct = default)
        => UpsertRelationshipAsync("Zettel", "id", newMemoryId, "SUPERSEDES", "Zettel", "id", oldMemoryId, null, ct);

    public Task<string[]> ExpandNeighborIdsAsync(string memoryId, int kHops = 2, CancellationToken ct = default)
    {
        var startId = $"Zettel:{memoryId}";
        var visited = new HashSet<string>(StringComparer.Ordinal) { startId };
        var frontier = new Queue<(string Id, int Depth)>();
        frontier.Enqueue((startId, 0));
        var results = new List<string>();

        while (frontier.Count > 0)
        {
            var (current, depth) = frontier.Dequeue();
            if (depth >= kHops) { continue; }
            foreach (var edge in State.Edges.Values.Where(e => e.FromId == current))
            {
                if (visited.Add(edge.ToId))
                {
                    results.Add(edge.ToId.StartsWith("Zettel:", StringComparison.Ordinal) ? edge.ToId["Zettel:".Length..] : edge.ToId);
                    frontier.Enqueue((edge.ToId, depth + 1));
                }
            }
        }

        return Task.FromResult(results.ToArray());
    }
}
