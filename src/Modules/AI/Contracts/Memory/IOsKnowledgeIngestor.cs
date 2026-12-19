using Orleans;

namespace IntoChat.OS.Modules.AI.Memory;

public enum KnowledgeIngestStatus { Ingested = 0, Deduplicated = 1, RejectedVaultOrPii = 2, RejectedEmpty = 3 }

[GenerateSerializer, Alias("ai.knowledge.graph-node")]
public sealed record KnowledgeGraphNode(
    [property: Id(0)] string NodeId, [property: Id(1)] string[] Labels, [property: Id(2)] Dictionary<string, string>? Properties = null);

[GenerateSerializer, Alias("ai.knowledge.graph-edge")]
public sealed record KnowledgeGraphEdge(
    [property: Id(0)] string FromNodeId, [property: Id(1)] string ToNodeId,
    [property: Id(2)] string RelationshipType, [property: Id(3)] float Weight = 1.0f);

[GenerateSerializer, Alias("ai.knowledge.envelope")]
public sealed record KnowledgeEnvelope(
    [property: Id(0)] string BrainId, [property: Id(1)] string SourceId, [property: Id(2)] string SourceKind,
    [property: Id(3)] string Collection, [property: Id(4)] string Title, [property: Id(5)] string Text,
    [property: Id(6)] DateTimeOffset OccurredAt, [property: Id(7)] string? ContentSha256 = null,
    [property: Id(8)] string[]? Tags = null, [property: Id(9)] Dictionary<string, string>? Metadata = null,
    [property: Id(10)] KnowledgeGraphNode[]? GraphNodes = null, [property: Id(11)] KnowledgeGraphEdge[]? GraphEdges = null,
    [property: Id(12)] bool SkipStateStore = false);

[GenerateSerializer, Alias("ai.knowledge.ingest-result")]
public sealed record KnowledgeIngestResult(
    [property: Id(0)] string SourceId, [property: Id(1)] string ContentSha256, [property: Id(2)] KnowledgeIngestStatus Status,
    [property: Id(3)] string? RejectionReason = null, [property: Id(4)] bool StateWritten = false,
    [property: Id(5)] bool VectorWritten = false, [property: Id(6)] bool GraphWritten = false);

public interface IOsKnowledgeIngestor
{
    ValueTask<KnowledgeIngestResult> IngestAsync(KnowledgeEnvelope envelope, CancellationToken ct = default);
    ValueTask<IReadOnlyList<KnowledgeIngestResult>> IngestBatchAsync(IReadOnlyList<KnowledgeEnvelope> envelopes, CancellationToken ct = default);
    bool IsBlockedByVaultOrPiiGate(KnowledgeEnvelope envelope, out string? reason);
}
