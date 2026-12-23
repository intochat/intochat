using System.Globalization;
using IntoChat.Modules.RelateDb;
using IntoChat.State;

namespace IntoChat.Modules.Infrastructure.Storage;

public sealed class RelateDbBrainGraphStore : IBrainGraphStore
{
    private readonly IRelateGraphs _graphs;
    private readonly IBrainGraphStore? _fallback;

    public RelateDbBrainGraphStore(IRelateGraphs graphs)
        : this(graphs, fallback: null)
    {
    }

    internal RelateDbBrainGraphStore(IRelateGraphs graphs, IBrainGraphStore? fallback)
    {
        _graphs = graphs ?? throw new ArgumentNullException(nameof(graphs));
        _fallback = fallback;
    }

    public async ValueTask UpsertGraphBatchAsync(
        BrainId brain,
        IReadOnlyList<GraphNodeRecord> nodes,
        IReadOnlyList<GraphEdgeRecord> edges,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ct.ThrowIfCancellationRequested();

        var store = _graphs.For(brain);
        if (!store.IsAvailable)
        {
            if (_fallback is not null)
            {
                await _fallback.UpsertGraphBatchAsync(brain, nodes, edges, ct).ConfigureAwait(false);
                return;
            }

            throw new InvalidOperationException($"Graph store unavailable for brain '{brain.Value}'.");
        }

        await PersistGraphRecordsAsync(store, nodes, edges, ct).ConfigureAwait(false);
    }

    public async ValueTask<GraphQueryRows> QueryAsync(
        BrainId brain,
        string query,
        IReadOnlyDictionary<string, object?>? parameters,
        GraphQueryLimits limits,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentNullException.ThrowIfNull(limits);
        ct.ThrowIfCancellationRequested();

        var store = _graphs.For(brain);
        if (!store.IsAvailable)
        {
            if (_fallback is not null)
            {
                return await _fallback.QueryAsync(brain, query, parameters, limits, ct).ConfigureAwait(false);
            }

            throw new InvalidOperationException($"Graph store unavailable for brain '{brain.Value}'.");
        }

        var res = await store.QueryBoundedAsync(query, parameters, new RelateQueryBounds(limits.MaxRows, limits.AllowWrites), ct).ConfigureAwait(false);
        return new GraphQueryRows(res.Columns, res.Rows, res.ElapsedMs, res.Error);
    }

    public async ValueTask<IReadOnlyList<GraphEdgeRecord>> LoadWorkingEdgesAsync(BrainId brain, int maxEdges, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (maxEdges <= 0)
        {
            return [];
        }

        var store = _graphs.For(brain);
        if (store.IsAvailable)
        {
            var list = await QueryStoredWorkingEdgesAsync(store, maxEdges, ct).ConfigureAwait(false);
            if (list.Count > 0)
            {
                return list;
            }
        }

        if (_fallback is not null)
        {
            return await _fallback.LoadWorkingEdgesAsync(brain, maxEdges, ct).ConfigureAwait(false);
        }

        return [];
    }

    private static async ValueTask PersistGraphRecordsAsync(
        IRelateGraphStore store,
        IReadOnlyList<GraphNodeRecord> nodes,
        IReadOnlyList<GraphEdgeRecord> edges,
        CancellationToken ct)
    {
        foreach (var node in nodes)
        {
            var label = node.Labels.Count > 0 && !string.IsNullOrWhiteSpace(node.Labels[0]) ? node.Labels[0] : "Concept";
            await store.UpsertNodeAsync(label, "id", node.NodeId, node.Properties, ct).ConfigureAwait(false);
        }

        foreach (var edge in edges)
        {
            var props = new Dictionary<string, object?>(StringComparer.Ordinal) { ["weight"] = (double)edge.Weight, ["updatedUnixMs"] = edge.UpdatedAtUnixMs };
            if (edge.Properties is not null)
            {
                foreach (var (k, v) in edge.Properties) { props[k] = v; }
            }

            var relType = string.IsNullOrWhiteSpace(edge.RelationshipType) ? "RESONATES_WITH" : edge.RelationshipType;
            await store.UpsertRelationshipAsync("Concept", "id", edge.FromNodeId, relType, "Concept", "id", edge.ToNodeId, props, ct).ConfigureAwait(false);
        }
    }

    private static async ValueTask<List<GraphEdgeRecord>> QueryStoredWorkingEdgesAsync(IRelateGraphStore store, int maxEdges, CancellationToken ct)
    {
        var res = await store.QueryBoundedAsync(
            "MATCH (a)-[r]->(b) RETURN a.id AS fromId, b.id AS toId, type(r) AS relType, r.weight AS weight, r.updatedUnixMs AS updatedUnixMs LIMIT $limit",
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["limit"] = maxEdges },
            new RelateQueryBounds(maxEdges, AllowWrites: false),
            ct).ConfigureAwait(false);
        if (!res.Succeeded || res.Rows.Count == 0)
        {
            return [];
        }

        var list = new List<GraphEdgeRecord>(res.Rows.Count);
        foreach (var row in res.Rows)
        {
            if (MapWorkingEdgeRow(row) is { } edge) { list.Add(edge); }
        }

        return list;
    }

    private static GraphEdgeRecord? MapWorkingEdgeRow(IReadOnlyDictionary<string, object?> row)
    {
        var from = row.GetValueOrDefault("fromId")?.ToString();
        var to = row.GetValueOrDefault("toId")?.ToString();
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to)) { return null; }

        var rel = row.GetValueOrDefault("relType")?.ToString() ?? "RESONATES_WITH";
        var w = row.GetValueOrDefault("weight") is IConvertible wc ? Convert.ToSingle(wc, CultureInfo.InvariantCulture) : 0.5f;
        var ts = row.GetValueOrDefault("updatedUnixMs") is IConvertible tc ? Convert.ToInt64(tc, CultureInfo.InvariantCulture) : 0L;
        return new GraphEdgeRecord(from, to, rel, w, ts);
    }
}
