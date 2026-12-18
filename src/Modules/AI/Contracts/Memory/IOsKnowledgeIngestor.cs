using Orleans;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>Outcome of ingesting a single <see cref="KnowledgeEnvelope"/> through <see cref="IOsKnowledgeIngestor"/>.</summary>
public enum KnowledgeIngestStatus
{
    Ingested = 0,
    Deduplicated = 1,
    RejectedVaultOrPii = 2,
    RejectedEmpty = 3,
}

/// <summary>AOT-safe graph node payload carried by a <see cref="KnowledgeEnvelope"/>.</summary>
[GenerateSerializer, Alias("ai.knowledge.graph-node")]
public sealed record KnowledgeGraphNode(
    [property: Id(0)] string NodeId,
    [property: Id(1)] string[] Labels,
    [property: Id(2)] Dictionary<string, string>? Properties = null);

/// <summary>AOT-safe graph edge payload carried by a <see cref="KnowledgeEnvelope"/>.</summary>
[GenerateSerializer, Alias("ai.knowledge.graph-edge")]
public sealed record KnowledgeGraphEdge(
    [property: Id(0)] string FromNodeId,
    [property: Id(1)] string ToNodeId,
    [property: Id(2)] string RelationshipType,
    [property: Id(3)] float Weight = 1.0f);

/// <summary>
/// Canonical AOT-safe ingestion envelope emitted by all memory producers (episodes, SQLite imports,
/// knot source ingestion, and facts) into <see cref="IOsKnowledgeIngestor"/>.
/// </summary>
[GenerateSerializer, Alias("ai.knowledge.envelope")]
public sealed record KnowledgeEnvelope(
    [property: Id(0)] string BrainId,
    [property: Id(1)] string SourceId,
    [property: Id(2)] string SourceKind,
    [property: Id(3)] string Collection,
    [property: Id(4)] string Title,
    [property: Id(5)] string Text,
    [property: Id(6)] DateTimeOffset OccurredAt,
    [property: Id(7)] string? ContentSha256 = null,
    [property: Id(8)] string[]? Tags = null,
    [property: Id(9)] Dictionary<string, string>? Metadata = null,
    [property: Id(10)] KnowledgeGraphNode[]? GraphNodes = null,
    [property: Id(11)] KnowledgeGraphEdge[]? GraphEdges = null,
    [property: Id(12)] bool SkipStateStore = false);

/// <summary>Structured result for a single <see cref="KnowledgeEnvelope"/> ingestion attempt.</summary>
[GenerateSerializer, Alias("ai.knowledge.ingest-result")]
public sealed record KnowledgeIngestResult(
    [property: Id(0)] string SourceId,
    [property: Id(1)] string ContentSha256,
    [property: Id(2)] KnowledgeIngestStatus Status,
    [property: Id(3)] string? RejectionReason = null,
    [property: Id(4)] bool StateWritten = false,
    [property: Id(5)] bool VectorWritten = false,
    [property: Id(6)] bool GraphWritten = false);

/// <summary>
/// Single unified knowledge ingestion gateway enforcing pre-embed Vault/PII gating (<c>0</c> <c>pin-vault</c> leaks),
/// <c>ContentSha256</c> deduplication, canonical 384-d embedding, and atomic fan-out to
/// <c>IBrainStateStore</c>, <c>IBrainVectorStore</c>, and <c>IBrainGraphStore</c>.
/// </summary>
public interface IOsKnowledgeIngestor
{
    ValueTask<KnowledgeIngestResult> IngestAsync(KnowledgeEnvelope envelope, CancellationToken ct = default);

    ValueTask<IReadOnlyList<KnowledgeIngestResult>> IngestBatchAsync(
        IReadOnlyList<KnowledgeEnvelope> envelopes,
        CancellationToken ct = default);

    bool IsBlockedByVaultOrPiiGate(KnowledgeEnvelope envelope, out string? reason);
}
