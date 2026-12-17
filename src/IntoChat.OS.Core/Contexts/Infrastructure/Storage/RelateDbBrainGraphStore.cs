using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Orleans.Storage;

namespace IntoChat.OS.Modules.Infrastructure.Storage;


public sealed class RelateDbBrainGraphStore(IRelateGraphs graphs) : IBrainGraphStore
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, GraphEdgeRecord>> _fallbackEdges = new(StringComparer.Ordinal);

    public async ValueTask UpsertGraphBatchAsync(
        BrainId brain,
        IReadOnlyList<GraphNodeRecord> nodes,
        IReadOnlyList<GraphEdgeRecord> edges,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ct.ThrowIfCancellationRequested();

        var store = graphs.For(brain);
        var edgeMap = _fallbackEdges.GetOrAdd(brain.Value ?? "owner", static _ => new ConcurrentDictionary<string, GraphEdgeRecord>(StringComparer.Ordinal));
        foreach (var e in edges)
        {
            edgeMap[$"{e.FromNodeId}\u001f{e.RelationshipType}\u001f{e.ToNodeId}"] = e;
        }

        if (!store.IsAvailable)
        {
            return;
        }

        foreach (var node in nodes)
        {
            var label = node.Labels.Count > 0 && !string.IsNullOrWhiteSpace(node.Labels[0]) ? node.Labels[0] : "Concept";
            await store.UpsertNodeAsync(label, "id", node.NodeId, node.Properties, ct).ConfigureAwait(false);
        }

        foreach (var edge in edges)
        {
            var props = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["weight"] = (double)edge.Weight,
                ["updatedUnixMs"] = edge.UpdatedAtUnixMs,
            };
            if (edge.Properties is not null)
            {
                foreach (var (k, v) in edge.Properties)
                {
                    props[k] = v;
                }
            }

            var relType = string.IsNullOrWhiteSpace(edge.RelationshipType) ? "RESONATES_WITH" : edge.RelationshipType;
            await store.UpsertRelationshipAsync("Concept", "id", edge.FromNodeId, relType, "Concept", "id", edge.ToNodeId, props, ct).ConfigureAwait(false);
        }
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

        var store = graphs.For(brain);
        if (!store.IsAvailable)
        {
            return new GraphQueryRows([], [], 0, store.UnavailableReason);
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

        var store = graphs.For(brain);
        if (store.IsAvailable)
        {
            var res = await store.QueryBoundedAsync(
                "MATCH (a)-[r]->(b) RETURN a.id AS fromId, b.id AS toId, type(r) AS relType, r.weight AS weight, r.updatedUnixMs AS updatedUnixMs LIMIT $limit",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["limit"] = maxEdges },
                new RelateQueryBounds(maxEdges, AllowWrites: false),
                ct).ConfigureAwait(false);
            if (res.Succeeded && res.Rows.Count > 0)
            {
                var list = new List<GraphEdgeRecord>(res.Rows.Count);
                foreach (var row in res.Rows)
                {
                    var from = row.GetValueOrDefault("fromId")?.ToString();
                    var to = row.GetValueOrDefault("toId")?.ToString();
                    if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
                    {
                        continue;
                    }

                    var rel = row.GetValueOrDefault("relType")?.ToString() ?? "RESONATES_WITH";
                    var w = row.GetValueOrDefault("weight") is IConvertible wc ? Convert.ToSingle(wc, CultureInfo.InvariantCulture) : 0.5f;
                    var ts = row.GetValueOrDefault("updatedUnixMs") is IConvertible tc ? Convert.ToInt64(tc, CultureInfo.InvariantCulture) : 0L;
                    list.Add(new GraphEdgeRecord(from, to, rel, w, ts));
                }

                if (list.Count > 0)
                {
                    return list;
                }
            }
        }

        if (_fallbackEdges.TryGetValue(brain.Value ?? "owner", out var fallback))
        {
            return [.. fallback.Values.OrderByDescending(static e => e.UpdatedAtUnixMs).Take(maxEdges)];
        }

        return [];
    }
}
