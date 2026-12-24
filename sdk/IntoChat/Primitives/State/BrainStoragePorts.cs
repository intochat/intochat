namespace IntoChat.State;

public readonly record struct BrainRecordStamp(bool Exists, long Version, string? ETag);

public sealed record StoredStateRecord(byte[] Bytes, long Version, string? StateType, BrainRecordStamp Stamp);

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

public sealed record BrainJournalMetadataRecord(
    string FormatKey,
    string ETag,
    IReadOnlyDictionary<string, string> Properties);

public interface IBrainJournalMetadataStore
{
    ValueTask<bool> CreateJournalMetadataIfNotExistsAsync(
        string rawKey,
        string formatKey,
        IReadOnlyDictionary<string, string>? metadata,
        CancellationToken ct = default);

    ValueTask<BrainJournalMetadataRecord?> GetJournalMetadataAsync(string rawKey, CancellationToken ct = default);

    ValueTask<BrainJournalMetadataRecord?> UpdateJournalMetadataAsync(
        string rawKey,
        IReadOnlyDictionary<string, string>? set = null,
        IEnumerable<string>? remove = null,
        string? expectedETag = null,
        CancellationToken ct = default);

    ValueTask DeleteJournalAsync(string rawKey, CancellationToken ct = default);
}

public sealed record GraphNodeRecord(
    string NodeId,
    IReadOnlyList<string> Labels,
    IReadOnlyDictionary<string, object?> Properties);

public sealed record GraphEdgeRecord(
    string FromNodeId,
    string ToNodeId,
    string RelationshipType,
    float Weight,
    long UpdatedAtUnixMs,
    IReadOnlyDictionary<string, object?>? Properties = null);

public sealed record GraphQueryLimits(int MaxRows, bool AllowWrites = false);

public sealed record GraphQueryRows(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    double ElapsedMs,
    string? Error = null)
{
    public bool Succeeded => Error is null;
}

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

public sealed record VectorCompassEntry(
    string EntryId,
    string Kind,
    string Title,
    string Text,
    float[] Vector,
    long OccurredAtUnixMs,
    IReadOnlyDictionary<string, string>? Metadata = null);

public sealed record VectorCompassFilter(
    string? Kind = null,
    long? FromUnixMs = null,
    long? ToUnixMs = null,
    string? RequiredTagKey = null,
    string? RequiredTagValue = null);

public sealed record VectorCompassHit(
    string EntryId,
    string Collection,
    string Kind,
    string Title,
    string Text,
    double Score,
    long OccurredAtUnixMs,
    IReadOnlyDictionary<string, string>? Metadata = null);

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

public interface IBrainCasStore
{
    ValueTask<string> PutContentAsync(BrainId brain, ReadOnlyMemory<byte> content, CancellationToken ct = default);

    ValueTask<byte[]?> GetContentAsync(BrainId brain, string sha256Hex, CancellationToken ct = default);

    ValueTask<bool> HasShardAsync(string shardCid, CancellationToken ct = default);

    ValueTask PutShardAsync(string shardCid, ReadOnlyMemory<byte> sealedBytes, CancellationToken ct = default);

    ValueTask<byte[]?> GetShardAsync(string shardCid, CancellationToken ct = default);
}

public interface IBrainStorageSuite
{
    string Name { get; }

    bool IsVolatile { get; }

    void Register(Microsoft.Extensions.DependencyInjection.IServiceCollection services);
}
