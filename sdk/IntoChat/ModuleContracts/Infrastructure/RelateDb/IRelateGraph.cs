using System.Diagnostics;
using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.RelateDb;

public static class RelateDbTelemetry
{
    public const string SourceName = "IntoChat.RelateDb";
    public static readonly ActivitySource Source = new(SourceName);
}

public interface IRelateGraphs
{
    IRelateGraphStore For(BrainId brain);
}

public sealed record RelateQueryResult(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    double ElapsedMs,
    long NodesCreated = 0,
    long NodesDeleted = 0,
    long RelationshipsCreated = 0,
    long RelationshipsDeleted = 0,
    long PropertiesSet = 0,
    string? Error = null,
    bool Truncated = false)
{
    public bool Succeeded => Error is null;

    public static RelateQueryResult Failed(string error, double elapsedMs = 0)
        => new([], [], elapsedMs, Error: error);
}

public sealed record RelateQueryBounds(int MaxRows, bool AllowWrites = false);

public sealed record RelateGraphNode(
    string ElementId,
    IReadOnlyList<string> Labels,
    IReadOnlyDictionary<string, object?> Properties);

public sealed record RelateGraphRelationship(
    string ElementId,
    string Type,
    string StartNodeElementId,
    string EndNodeElementId,
    IReadOnlyDictionary<string, object?> Properties);

public sealed record RelateGraphSnapshot(
    IReadOnlyList<RelateGraphNode> Nodes,
    IReadOnlyList<RelateGraphRelationship> Relationships,
    IReadOnlyDictionary<string, int> LabelCounts,
    bool IsAvailable,
    string? UnavailableReason = null);

public interface IRelateGraphStore : IDisposable
{
    bool IsAvailable { get; }

    string? UnavailableReason { get; }

    Task<RelateQueryResult> QueryAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default);

    Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default);

    Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default);

    Task<RelateQueryResult> UpsertRelationshipAsync(
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default);

    Task<RelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default);
}

[Signal("relate.graph-mutated")]
public sealed record RelateGraphMutated(
    long NodesCreated,
    long NodesDeleted,
    long RelationshipsCreated,
    long RelationshipsDeleted,
    long PropertiesSet) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IRelateGraph
{
    const string TypeName = "relate.graph";
    const string DefaultKey = "default";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<RelateQueryResult> QueryRead(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 1000,
        CancellationToken ct = default);

    Task<RelateQueryResult> Mutate(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default);

    Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default);

    Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default);

    Task<RelateQueryResult> UpsertRelationshipAsync(
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<RelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default);

    Task FlushCheckpointAsync(CancellationToken ct = default) => Task.CompletedTask;
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IRelateGraphRead
{
    const string TypeName = "relate.graph.read";
    const string DefaultKey = "default";

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<RelateQueryResult> QueryRead(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 100,
        CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave]
    Task<RelateGraphSnapshot> Snapshot(
        int maxNodes = 100,
        int maxRelationships = 200,
        CancellationToken ct = default);
}
