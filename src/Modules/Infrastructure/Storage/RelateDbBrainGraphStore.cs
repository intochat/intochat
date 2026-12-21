using System.Globalization;
using System.Text;
using DigitalBrain;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.Infrastructure.Storage;

public sealed class RelateDbBrainGraphStore : IBrainGraphStore
{
    private const string SealAccount = "sovereign-graph";
    private const string SealContextPrefix = "IntoChatOS.RelateCheckpoint.v1:";

    private readonly IRelateGraphs _graphs;
    private readonly SqliteBrainGraphStore _sqliteFallback;
    private readonly SovereignHome? _home;
    private readonly IMasterKeyCustody? _custody;

    public RelateDbBrainGraphStore(
        IRelateGraphs graphs,
        SqliteBrainGraphStore? sqliteFallback = null,
        SovereignHome? home = null,
        IMasterKeyCustody? custody = null)
    {
        _graphs = graphs ?? throw new ArgumentNullException(nameof(graphs));
        _home = home;
        _custody = custody;
        _sqliteFallback = sqliteFallback ?? new SqliteBrainGraphStore(
            home ?? new SovereignHome(SovereignPersistenceMode.PortableAmnesic, Path.Combine(Path.GetTempPath(), "intochat-relate-fallback"), true, MasterKeyCustodyKind.EphemeralRam));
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

        await _sqliteFallback.UpsertGraphBatchAsync(brain, nodes, edges, ct).ConfigureAwait(false);
        var store = _graphs.For(brain);
        if (!store.IsAvailable)
        {
            return;
        }

        await PersistGraphRecordsAsync(store, nodes, edges, ct).ConfigureAwait(false);
        await SealCheckpointIfConfiguredAsync(brain, ct).ConfigureAwait(false);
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
            return await _sqliteFallback.QueryAsync(brain, query, parameters, limits, ct).ConfigureAwait(false);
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

        return await _sqliteFallback.LoadWorkingEdgesAsync(brain, maxEdges, ct).ConfigureAwait(false);
    }

    public async ValueTask SealCheckpointIfConfiguredAsync(BrainId brain, CancellationToken ct = default)
    {
        if (_home is null || _home.IsInMemory || _custody is null)
        {
            return;
        }

        var brainId = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
        var relatePath = _home.BrainRelatePath(brainId);
        var payload = TryReadRelateFileBytes(relatePath) ?? await BuildFallbackCheckpointPayloadAsync(brain, ct).ConfigureAwait(false);
        if (payload.Length == 0)
        {
            return;
        }

        var sealedBytes = CustodySealedFileStore.WrapPayload(_custody, SealAccount, SealContextPrefix + brainId, payload);
        await CustodySealedFileStore.WriteAtomicAsync(relatePath + ".sealed", sealedBytes, ct).ConfigureAwait(false);
    }

    private async ValueTask<byte[]> BuildFallbackCheckpointPayloadAsync(BrainId brain, CancellationToken ct)
    {
        var edges = await _sqliteFallback.LoadWorkingEdgesAsync(brain, 512, ct).ConfigureAwait(false);
        if (edges.Count == 0) { return []; }
        var sb = new StringBuilder();
        foreach (var e in edges)
        {
            _ = sb.Append(e.FromNodeId).Append('\t').Append(e.RelationshipType).Append('\t')
                .Append(e.ToNodeId).Append('\t').Append(e.Weight.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static byte[]? TryReadRelateFileBytes(string relatePath)
    {
        if (!File.Exists(relatePath)) { return null; }
        try
        {
            using var fs = new FileStream(relatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buf = new byte[checked((int)fs.Length)];
            fs.ReadExactly(buf);
            return buf;
        }
        catch (IOException)
        {
            return null;
        }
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
