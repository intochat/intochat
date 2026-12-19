namespace DigitalBrain.Graph;

public sealed record GraphEdgeHit(
    string SourceNodeId,
    string Relation,
    string TargetNodeId,
    double Weight,
    string Tier,
    bool Superseded = false);

public interface IKnowledgeOverlayGraph
{
    IAsyncEnumerable<GraphEdgeHit> QueryNeighborsAsync(
        string nodeId,
        string? relationFilter,
        int maxHops,
        CancellationToken ct = default);
}
