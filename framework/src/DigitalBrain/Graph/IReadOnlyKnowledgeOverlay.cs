using DigitalBrain.Capabilities.Mesh;

namespace DigitalBrain.Graph;

public sealed record KnowledgeOverlayNode(
    string NodeId,
    string Label,
    IReadOnlyDictionary<string, string> Properties);

public sealed record KnowledgeOverlayEdge(
    string SourceNodeId,
    string TargetNodeId,
    string RelationType,
    double Weight);

public interface IReadOnlyKnowledgeOverlay
{
    ShardCid PackCid { get; }

    KnowledgePackManifest Manifest { get; }

    ValueTask<KnowledgeOverlayNode?> GetNodeAsync(string nodeId, CancellationToken ct = default);

    ValueTask<IReadOnlyList<KnowledgeOverlayEdge>> GetOutgoingEdgesAsync(
        string nodeId,
        string? relationType = null,
        CancellationToken ct = default);

    ValueTask<IReadOnlyList<KnowledgeOverlayNode>> QueryByLabelAsync(
        string label,
        int limit = 64,
        CancellationToken ct = default);
}
