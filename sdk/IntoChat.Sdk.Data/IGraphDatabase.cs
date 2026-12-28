using Orleans.Concurrency;

namespace IntoChat.Sdk.Data;

[GenerateSerializer, Immutable, Alias("data.graph.node")]
public sealed record GraphNodeDto(
    [property: Id(0)] string Id,
    [property: Id(1)] string[] Labels,
    [property: Id(2)] Dictionary<string, string?> Properties);

[GenerateSerializer, Immutable, Alias("data.graph.edge")]
public sealed record GraphEdgeDto(
    [property: Id(0)] string Id,
    [property: Id(1)] string Type,
    [property: Id(2)] string FromId,
    [property: Id(3)] string ToId);

[GenerateSerializer, Immutable, Alias("data.graph.snapshot")]
public sealed record GraphSnapshot(
    [property: Id(0)] GraphNodeDto[] Nodes,
    [property: Id(1)] GraphEdgeDto[] Edges);

[GenerateSerializer, Immutable, Alias("data.graph.query-result")]
public sealed record GraphQueryResult(
    [property: Id(0)] string[] Columns,
    [property: Id(1)] Dictionary<string, string?>[] Rows,
    [property: Id(2)] long NodesCreated,
    [property: Id(3)] long RelationshipsCreated,
    [property: Id(4)] double ElapsedMs);

[GenerateSerializer, Alias("data.graph.mutated")]
[Signal("data.graph.mutated")]
public sealed record GraphMutated(
    [property: Id(0)] long NodesCreated,
    [property: Id(1)] long RelationshipsCreated) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey("default")]
public interface IGraphDatabase : INeuron
{
    public const string TypeName = "data.graph";

    [ReadOnly]
    Task<GraphQueryResult> QueryReadAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 1000,
        CancellationToken ct = default);

    Task<GraphQueryResult> MutateAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default);

    Task<GraphQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default);

    Task<GraphQueryResult> UpsertRelationshipAsync(
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default);

    [ReadOnly]
    Task<GraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default);

    Task FlushCheckpointAsync(CancellationToken ct = default);
}
