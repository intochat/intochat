using System.Runtime.CompilerServices;
using DigitalBrain.Graph;

namespace IntoChat.Mesh.Domain;

public sealed class TwoTierKnowledgeOverlayGraph(
    Func<string, string?, int, CancellationToken, ValueTask<IReadOnlyList<GraphEdgeHit>>>? csrTierQuery = null,
    Func<string, string?, int, CancellationToken, ValueTask<IReadOnlyList<GraphEdgeHit>>>? relateDbTierQuery = null)
    : IKnowledgeOverlayGraph
{
    private const string SupersedesRelation = "SUPERSEDES";

    private readonly Func<string, string?, int, CancellationToken, ValueTask<IReadOnlyList<GraphEdgeHit>>> _csrQuery =
        csrTierQuery ?? (static (_, _, _, _) => ValueTask.FromResult<IReadOnlyList<GraphEdgeHit>>([]));
    private readonly Func<string, string?, int, CancellationToken, ValueTask<IReadOnlyList<GraphEdgeHit>>> _relateQuery =
        relateDbTierQuery ?? (static (_, _, _, _) => ValueTask.FromResult<IReadOnlyList<GraphEdgeHit>>([]));

    public async IAsyncEnumerable<GraphEdgeHit> QueryNeighborsAsync(
        string nodeId,
        string? relationFilter,
        int maxHops,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxHops);

        var csrTask = _csrQuery(nodeId, relationFilter, maxHops, ct).AsTask();
        var relateTask = _relateQuery(nodeId, relationFilter, maxHops, ct).AsTask();
        await Task.WhenAll(csrTask, relateTask).ConfigureAwait(false);

        foreach (var hit in MergeAndRank(csrTask.Result, relateTask.Result, relationFilter))
        {
            ct.ThrowIfCancellationRequested();
            yield return hit;
        }
    }

    private static IReadOnlyList<GraphEdgeHit> MergeAndRank(
        IReadOnlyList<GraphEdgeHit> csrHits,
        IReadOnlyList<GraphEdgeHit> relateHits,
        string? relationFilter)
    {
        var supersededTargets = new HashSet<string>(
            relateHits
                .Where(static h => string.Equals(h.Relation, SupersedesRelation, StringComparison.OrdinalIgnoreCase))
                .Select(static h => h.TargetNodeId),
            StringComparer.Ordinal);

        var merged = new Dictionary<(string Source, string Relation, string Target), GraphEdgeHit>();
        foreach (var hit in csrHits)
        {
            if (supersededTargets.Contains(hit.TargetNodeId) || !MatchesFilter(hit, relationFilter))
            {
                continue;
            }

            merged[(hit.SourceNodeId, hit.Relation, hit.TargetNodeId)] = hit;
        }

        foreach (var hit in relateHits)
        {
            if (string.Equals(hit.Relation, SupersedesRelation, StringComparison.OrdinalIgnoreCase)
                || !MatchesFilter(hit, relationFilter))
            {
                continue;
            }

            merged[(hit.SourceNodeId, hit.Relation, hit.TargetNodeId)] = hit;
        }

        return [.. merged.Values.OrderByDescending(static h => h.Weight)];
    }

    private static bool MatchesFilter(GraphEdgeHit hit, string? relationFilter)
        => string.IsNullOrWhiteSpace(relationFilter)
            || string.Equals(hit.Relation, relationFilter, StringComparison.OrdinalIgnoreCase);
}
