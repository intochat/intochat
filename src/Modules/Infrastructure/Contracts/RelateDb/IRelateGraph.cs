using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.RelateDb;

/// <summary>OpenTelemetry instrumentation source for embedded RelateDB Cypher operations.</summary>
public static class RelateDbTelemetry
{
    public const string SourceName = "IntoChat.RelateDb";
    public static readonly ActivitySource Source = new(SourceName);
}

// The host's RelateDB stores, one per brain: the graph of a brain is its own, never shared with another brain.
public interface IRelateGraphs
{
    IRelateGraphStore For(BrainId brain);
}

/// <summary>Result of executing a Cypher 25 statement against the embedded RelateDB graph engine.</summary>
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

/// <summary>
/// The bounds of one <see cref="IRelateGraph.QueryBoundedAsync"/> statement: at most <paramref name="MaxRows"/> rows come back,
/// and a statement the engine plans as a write, read-write or schema statement runs only when <paramref name="AllowWrites"/> is set.
/// </summary>
public sealed record RelateQueryBounds(int MaxRows, bool AllowWrites = false);

/// <summary>A node in a RelateDB graph snapshot.</summary>
public sealed record RelateGraphNode(
    string ElementId,
    IReadOnlyList<string> Labels,
    IReadOnlyDictionary<string, object?> Properties);

/// <summary>A directed relationship in a RelateDB graph snapshot.</summary>
public sealed record RelateGraphRelationship(
    string ElementId,
    string Type,
    string StartNodeElementId,
    string EndNodeElementId,
    IReadOnlyDictionary<string, object?> Properties);

/// <summary>A live snapshot of nodes, relationships, and label counts in the embedded RelateDB store.</summary>
public sealed record RelateGraphSnapshot(
    IReadOnlyList<RelateGraphNode> Nodes,
    IReadOnlyList<RelateGraphRelationship> Relationships,
    IReadOnlyDictionary<string, int> LabelCounts,
    bool IsAvailable,
    string? UnavailableReason = null);

/// <summary>Per-brain embedded Cypher 25 graph store backed in-process by Ambystech.Relate.</summary>
public interface IRelateGraphStore : IDisposable
{
    /// <summary>True when the native embedded RelateDB engine initialized cleanly on this runtime.</summary>
    bool IsAvailable { get; }

    /// <summary>When <see cref="IsAvailable"/> is false, explains why native initialization was unavailable.</summary>
    string? UnavailableReason { get; }

    /// <summary>Executes a parameterized Cypher 25 query and returns materialized columns, rows, and counters.</summary>
    Task<RelateQueryResult> QueryAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default);

    /// <summary>
    /// Runs one statement within <paramref name="bounds"/>. The engine plans it first (<c>EXPLAIN</c>) and classifies it; a statement
    /// it does not classify as a read is refused unless <see cref="RelateQueryBounds.AllowWrites"/>, and a read runs in a transaction
    /// that is rolled back. The statement, its parameters and its rows are never logged or put on a trace.
    /// </summary>
    Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default);

    /// <summary>Upserts a node by label and key property, merging any additional properties.</summary>
    Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default);

    /// <summary>Upserts a directed relationship between two keyed nodes (creating endpoint nodes if absent).</summary>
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

    /// <summary>Reads a bounded live snapshot of nodes, relationships, and label counts for Studio and 3D Brain views.</summary>
    Task<RelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default);
}

/// <summary>Published when a RelateDB mutation modifies nodes, relationships, or properties in a brain's graph.</summary>
[Signal("relate.graph-mutated")]
public sealed record RelateGraphMutated(
    long NodesCreated,
    long NodesDeleted,
    long RelationshipsCreated,
    long RelationshipsDeleted,
    long PropertiesSet) : Signal;

/// <summary>Neuron contract for a brain's embedded Cypher 25 graph database.</summary>
[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IRelateGraph
{
    const string TypeName = "relate.graph";
    const string DefaultKey = "default";

    /// <summary>Executes a read-only parameterized Cypher 25 query with a bounded timeout and row limit.</summary>
    [ReadOnlyCall, Interleaves]
    Task<RelateQueryResult> QueryRead(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 1000,
        CancellationToken ct = default);

    /// <summary>Executes a write-gated parameterized Cypher 25 mutation with a bounded timeout.</summary>
    Task<RelateQueryResult> Mutate(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default);

    /// <summary>
    /// Runs one statement within <paramref name="bounds"/>. The engine plans it first (<c>EXPLAIN</c>) and classifies it;
    /// a statement it does not classify as a read is refused unless <see cref="RelateQueryBounds.AllowWrites"/> is set and
    /// the caller is authorized.
    /// </summary>
    Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default);

    /// <summary>Upserts a node by label and key property, merging any additional properties.</summary>
    Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default);

    /// <summary>Upserts a directed relationship between two keyed nodes (creating endpoint nodes if absent).</summary>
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

    /// <summary>Reads a bounded live snapshot of nodes, relationships, and label counts for Studio and 3D Brain views.</summary>
    [ReadOnlyCall, Interleaves]
    Task<RelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default);

    /// <summary>Immediately flushes any dirty local SSD mmap graph state to durable Azure Blob checkpoint storage.</summary>
    Task FlushCheckpointAsync(CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>
/// Read-only neuron contract for a brain's embedded Cypher 25 graph database, safe for agent tool exposure.
/// Strictly refuses writes, mutations, and schema DDL.
/// </summary>
[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IRelateGraphRead
{
    const string TypeName = "relate.graph.read";
    const string DefaultKey = "default";

    /// <summary>Executes a read-only parameterized Cypher 25 query (MATCH / RETURN) with clamped bounds and timeout.</summary>
    [ReadOnlyCall, Interleaves]
    Task<RelateQueryResult> QueryRead(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 100,
        CancellationToken ct = default);

    /// <summary>Reads a bounded read-only snapshot of nodes, relationships, and label counts in this brain's graph.</summary>
    [ReadOnlyCall, Interleaves]
    Task<RelateGraphSnapshot> Snapshot(
        int maxNodes = 100,
        int maxRelationships = 200,
        CancellationToken ct = default);
}
