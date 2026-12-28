using IntoChat.Sdk.Data;
using IntoChat.Sdk.Memory;
using Orleans.Runtime;
using RelateDb.Software.Relate.Contracts;

namespace RelateDb.Software.Relate.Internal;

/// <summary>
/// Bounded (&lt;1 KB) Orleans grain header state for <see cref="RelateGraph"/>.
/// All nodes and relationships live outside Orleans grain state in <see cref="IGraphStore"/>
/// (<c>Ambystech.Relate</c> <c>.rl</c> or PostgreSQL/<c>pgrust</c> recursive CTE fallback).
/// </summary>
[GenerateSerializer, Alias("relate.graph.header-state")]
internal sealed class RelateGraphHeaderState
{
    [Id(0)] public long MutationCount { get; set; }
    [Id(1)] public string ActiveBackend { get; set; } = RelateOptions.BackendRelateRl;
    [Id(2)] public DateTimeOffset LastUpdatedUtc { get; set; }
}

[GrainType(IGraphDatabase.TypeName)]
internal sealed class RelateGraph(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<RelateGraphHeaderState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses,
    IGraphStore backingStore)
    : Neuron<RelateGraphHeaderState>(state, synapses), IGraphDatabase, IMemoryGraph
{
    public Task<GraphQueryResult> QueryReadAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 1000,
        CancellationToken ct = default)
    {
        CypherReadOnlyGuard.EnsureReadOnly(cypher);
        return backingStore.QueryReadAsync(Id.Brain, cypher, parameters, maxRows, ct);
    }

    public async Task<GraphQueryResult> MutateAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
    {
        var result = await backingStore.MutateAsync(Id.Brain, cypher, parameters, ct);
        await RecordMutationAsync(result.NodesCreated, result.RelationshipsCreated, ct);
        return result;
    }

    public async Task<GraphQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
    {
        var result = await backingStore.UpsertNodeAsync(Id.Brain, label, keyProperty, keyValue, properties, ct);
        await RecordMutationAsync(result.NodesCreated, result.RelationshipsCreated, ct);
        return result;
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
        var result = await backingStore.UpsertRelationshipAsync(
            Id.Brain,
            fromLabel,
            fromKeyProperty,
            fromKeyValue,
            relationshipType,
            toLabel,
            toKeyProperty,
            toKeyValue,
            properties,
            ct);
        await RecordMutationAsync(result.NodesCreated, result.RelationshipsCreated, ct);
        return result;
    }

    public Task<GraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default)
        => backingStore.SnapshotAsync(Id.Brain, maxNodes, maxRelationships, ct);

    public async Task FlushCheckpointAsync(CancellationToken ct = default)
    {
        await backingStore.FlushCheckpointAsync(Id.Brain, ct);
        await Store(State);
    }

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
        => backingStore.ExpandNeighborIdsAsync(Id.Brain, memoryId, kHops, ct);

    private async Task RecordMutationAsync(long nodesCreated, long relationshipsCreated, CancellationToken ct)
    {
        State.MutationCount++;
        State.ActiveBackend = backingStore.BackendName;
        State.LastUpdatedUtc = Clock.GetUtcNow();
        await Store(State);
        await Emit(new GraphMutated(nodesCreated, relationshipsCreated), ct);
    }
}
