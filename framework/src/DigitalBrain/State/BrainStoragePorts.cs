namespace DigitalBrain.State;

/// <summary>Concurrency stamp for a single durable state record.</summary>
public readonly record struct BrainRecordStamp(bool Exists, long Version, string? ETag);

/// <summary>Loaded durable state record with its concurrency stamp.</summary>
public sealed record StoredStateRecord(byte[] Bytes, long Version, string? StateType, BrainRecordStamp Stamp);

/// <summary>Port 1: ACID transactional neuron/grain state, append-only durable WAL segments, and sealed key-ring items.</summary>
public interface IBrainStateStore
{
    ValueTask<StoredStateRecord?> ReadRecordAsync(BrainId brain, string storeName, string ownerKey, string stateName, CancellationToken ct = default);

    ValueTask<BrainRecordStamp> WriteRecordAsync(
        BrainId brain,
        string storeName,
        string ownerKey,
        string stateName,
        ReadOnlyMemory<byte> payload,
        string? stateType,
        BrainRecordStamp expected,
        CancellationToken ct = default);

    ValueTask<BrainRecordStamp> ClearRecordAsync(
        BrainId brain,
        string storeName,
        string ownerKey,
        string stateName,
        BrainRecordStamp expected,
        CancellationToken ct = default);

    ValueTask AppendWalSegmentAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> segmentBytes, CancellationToken ct = default);

    IAsyncEnumerable<ReadOnlyMemory<byte>> ReadWalSegmentsAsync(BrainId brain, string grainType, string grainKey, CancellationToken ct = default);

    ValueTask ReplaceWalSnapshotAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> compactedSnapshot, CancellationToken ct = default);

    ValueTask<IReadOnlyList<(string Name, byte[] Payload)>> ReadKeyRingAsync(string scope, CancellationToken ct = default);

    ValueTask WriteKeyRingEntryAsync(string scope, string friendlyName, ReadOnlyMemory<byte> payload, CancellationToken ct = default);
}

/// <summary>Node entry persisted in Graph A long-term associative lineage.</summary>
public sealed record GraphNodeRecord(
    string NodeId,
    IReadOnlyList<string> Labels,
    IReadOnlyDictionary<string, object?> Properties);

/// <summary>Directed weighted relationship persisted in Graph A.</summary>
public sealed record GraphEdgeRecord(
    string FromNodeId,
    string ToNodeId,
    string RelationshipType,
    float Weight,
    long UpdatedAtUnixMs,
    IReadOnlyDictionary<string, object?>? Properties = null);

/// <summary>Execution bounds for a Graph A query.</summary>
public sealed record GraphQueryLimits(int MaxRows, bool AllowWrites = false);

/// <summary>Tabular result returned by a Graph A query.</summary>
public sealed record GraphQueryRows(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    double ElapsedMs,
    string? Error = null)
{
    public bool Succeeded => Error is null;
}

/// <summary>Port 2: Graph A durable associative node/edge lineage and property-graph queries.</summary>
public interface IBrainGraphStore
{
    ValueTask UpsertGraphBatchAsync(
        BrainId brain,
        IReadOnlyList<GraphNodeRecord> nodes,
        IReadOnlyList<GraphEdgeRecord> edges,
        CancellationToken ct = default);

    ValueTask<GraphQueryRows> QueryAsync(
        BrainId brain,
        string query,
        IReadOnlyDictionary<string, object?>? parameters,
        GraphQueryLimits limits,
        CancellationToken ct = default);

    ValueTask<IReadOnlyList<GraphEdgeRecord>> LoadWorkingEdgesAsync(BrainId brain, int maxEdges, CancellationToken ct = default);
}

/// <summary>Dense vector + metadata entry indexed in the sensory vector spotlight.</summary>
public sealed record VectorCompassEntry(
    string EntryId,
    string Kind,
    string Title,
    string Text,
    float[] Vector,
    long OccurredAtUnixMs,
    IReadOnlyDictionary<string, string>? Metadata = null);

/// <summary>Optional metadata and temporal window filter for sensory vector lookup.</summary>
public sealed record VectorCompassFilter(
    string? Kind = null,
    long? FromUnixMs = null,
    long? ToUnixMs = null,
    string? RequiredTagKey = null,
    string? RequiredTagValue = null);

/// <summary>Ranked candidate seed node returned by the sensory vector spotlight.</summary>
public sealed record VectorCompassHit(
    string EntryId,
    string Collection,
    string Kind,
    string Title,
    string Text,
    double Score,
    long OccurredAtUnixMs,
    IReadOnlyDictionary<string, string>? Metadata = null);

/// <summary>Port 3: Sensory Top-K vector + lexical spotlight waking Graph B seed nodes.</summary>
public interface IBrainVectorStore
{
    ValueTask UpsertBatchAsync(BrainId brain, string collection, IReadOnlyList<VectorCompassEntry> entries, CancellationToken ct = default);

    ValueTask<IReadOnlyList<VectorCompassHit>> SearchTopKAsync(
        BrainId brain,
        string? collection,
        ReadOnlyMemory<float> queryVector,
        string? lexicalQuery,
        VectorCompassFilter? filter,
        int topK,
        CancellationToken ct = default);

    ValueTask InhibitEntryAsync(BrainId brain, string entryId, long inhibitedAtUnixMs, CancellationToken ct = default);
}

/// <summary>Port 4: Content-addressed SHA-256 media streams and Merkle sync shards.</summary>
public interface IBrainCasStore
{
    ValueTask<string> PutContentAsync(BrainId brain, ReadOnlyMemory<byte> content, CancellationToken ct = default);

    ValueTask<byte[]?> GetContentAsync(BrainId brain, string sha256Hex, CancellationToken ct = default);

    ValueTask<bool> HasShardAsync(string shardCid, CancellationToken ct = default);

    ValueTask PutShardAsync(string shardCid, ReadOnlyMemory<byte> sealedBytes, CancellationToken ct = default);

    ValueTask<byte[]?> GetShardAsync(string shardCid, CancellationToken ct = default);
}

/// <summary>Cohesive 4-port persistence suite binding State, Graph A, Vector Spotlight, and Content-Addressed Storage.</summary>
public interface IBrainStorageSuite
{
    string Name { get; }

    bool IsVolatile { get; }

    void Register(Microsoft.Extensions.DependencyInjection.IServiceCollection services);
}
