using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.Infrastructure.Storage;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(Dictionary<string, string?>))]
internal sealed partial class SqliteGraphJsonContext : JsonSerializerContext;

public sealed partial class SqliteBrainGraphStore(SovereignHome home) : IBrainGraphStore, IDisposable
{
    private static readonly Regex ForbiddenSqlRx = new(
        @"(;|--|\b(INSERT|UPDATE|DELETE|DROP|ALTER|CREATE|REPLACE|ATTACH|DETACH|PRAGMA|VACUUM|REINDEX|load_extension)\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly SovereignHome _home = home ?? throw new ArgumentNullException(nameof(home));
    private readonly ConcurrentDictionary<string, SqliteConnection> _inMemoryHolders = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _initializedDbs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _writeGates = new(StringComparer.Ordinal);
    private bool _disposed;

    public async ValueTask UpsertGraphBatchAsync(
        BrainId brain, IReadOnlyList<GraphNodeRecord> nodes, IReadOnlyList<GraphEdgeRecord> edges, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ct.ThrowIfCancellationRequested();
        if (nodes.Count == 0 && edges.Count == 0) { return; }

        var connStr = PrepareDatabase(brain);
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await SqliteConnectionHelper.WithTransactionAsync(connStr, GetGate(connStr), async (conn, tx) =>
        {
            await UpsertNodesInTxAsync(conn, tx, nodes, nowMs, ct).ConfigureAwait(false);
            await UpsertEdgesInTxAsync(conn, tx, edges, ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async ValueTask<GraphQueryRows> QueryAsync(
        BrainId brain, string query, IReadOnlyDictionary<string, object?>? parameters, GraphQueryLimits limits, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentNullException.ThrowIfNull(limits);
        ct.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();
        var trimmed = query.Trim();

        if (trimmed.StartsWith("MATCH (a)-[r]->(b)", StringComparison.OrdinalIgnoreCase))
        {
            return await QueryWorkingEdgeRowsAsync(brain, limits.MaxRows, sw, ct).ConfigureAwait(false);
        }

        if (trimmed.StartsWith("KHOP", StringComparison.OrdinalIgnoreCase) || (parameters is not null && parameters.ContainsKey("startNodeId")))
        {
            return await ExecuteKHopQueryAsync(brain, parameters, limits.MaxRows, sw, ct).ConfigureAwait(false);
        }

        return await ExecuteBoundedSqlAsync(brain, trimmed, parameters, limits, sw, ct).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<GraphEdgeRecord>> LoadWorkingEdgesAsync(BrainId brain, int maxEdges, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (maxEdges <= 0) { return []; }
        var connStr = PrepareDatabase(brain);
        return await SqliteConnectionHelper.QueryListAsync(
            connStr, "SELECT from_node_id, to_node_id, rel_type, weight, updated_unix_ms, properties_json FROM graph_edges ORDER BY updated_unix_ms DESC LIMIT $limit;",
            MapEdgeRecord, ct, ("$limit", maxEdges)).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<GraphEdgeRecord>> TraverseKHopAsync(
        BrainId brain, string startNodeId, int maxHops, int maxRows = 128, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startNodeId);
        ct.ThrowIfCancellationRequested();
        var connStr = PrepareDatabase(brain);
        const string sql = """
            WITH RECURSIVE k_hop(from_node_id, to_node_id, rel_type, weight, updated_unix_ms, properties_json, depth, visited) AS (
                SELECT from_node_id, to_node_id, rel_type, weight, updated_unix_ms, properties_json, 1, ',' || from_node_id || ',' || to_node_id || ','
                FROM graph_edges WHERE from_node_id = $start
                UNION ALL
                SELECT e.from_node_id, e.to_node_id, e.rel_type, e.weight, e.updated_unix_ms, e.properties_json, k.depth + 1, k.visited || e.to_node_id || ','
                FROM graph_edges e JOIN k_hop k ON e.from_node_id = k.to_node_id
                WHERE k.depth < $hops AND instr(k.visited, ',' || e.to_node_id || ',') = 0
            )
            SELECT DISTINCT from_node_id, to_node_id, rel_type, weight, updated_unix_ms, properties_json
            FROM k_hop ORDER BY updated_unix_ms DESC LIMIT $limit;
            """;
        return await SqliteConnectionHelper.QueryListAsync(
            connStr, sql, MapEdgeRecord, ct, ("$start", startNodeId), ("$hops", Math.Clamp(maxHops, 1, 8)), ("$limit", Math.Clamp(maxRows, 1, 2000))).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        foreach (var (_, conn) in _inMemoryHolders) { conn.Dispose(); }
        _inMemoryHolders.Clear();
    }

    private async ValueTask<GraphQueryRows> QueryWorkingEdgeRowsAsync(BrainId brain, int maxRows, Stopwatch sw, CancellationToken ct)
    {
        var edges = await LoadWorkingEdgesAsync(brain, Math.Clamp(maxRows, 1, 2000), ct).ConfigureAwait(false);
        return ToEdgeRowsResult(edges, sw);
    }

    private async ValueTask<GraphQueryRows> ExecuteKHopQueryAsync(
        BrainId brain, IReadOnlyDictionary<string, object?>? parameters, int maxRows, Stopwatch sw, CancellationToken ct)
    {
        var start = parameters?.GetValueOrDefault("startNodeId")?.ToString();
        if (string.IsNullOrWhiteSpace(start))
        {
            return new GraphQueryRows([], [], sw.Elapsed.TotalMilliseconds, "KHOP traversal requires a non-empty 'startNodeId' parameter.");
        }

        var hops = parameters?.GetValueOrDefault("hops") is IConvertible c ? Convert.ToInt32(c, CultureInfo.InvariantCulture) : 2;
        return ToEdgeRowsResult(await TraverseKHopAsync(brain, start, hops, maxRows, ct).ConfigureAwait(false), sw);
    }

    private static GraphQueryRows ToEdgeRowsResult(IReadOnlyList<GraphEdgeRecord> edges, Stopwatch sw)
    {
        string[] cols = ["fromId", "toId", "relType", "weight", "updatedUnixMs"];
        var rows = edges.Select(static e => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["fromId"] = e.FromNodeId,
            ["toId"] = e.ToNodeId,
            ["relType"] = e.RelationshipType,
            ["weight"] = (double)e.Weight,
            ["updatedUnixMs"] = e.UpdatedAtUnixMs,
        }).ToArray();
        return new GraphQueryRows(cols, rows, sw.Elapsed.TotalMilliseconds);
    }

    private async ValueTask<GraphQueryRows> ExecuteBoundedSqlAsync(
        BrainId brain, string sql, IReadOnlyDictionary<string, object?>? parameters, GraphQueryLimits limits, Stopwatch sw, CancellationToken ct)
    {
        var normalized = sql.TrimEnd(';', ' ', '\t', '\r', '\n');
        var isReadOnly = (normalized.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) || normalized.StartsWith("WITH", StringComparison.OrdinalIgnoreCase))
            && !ForbiddenSqlRx.IsMatch(normalized);
        if (!isReadOnly)
        {
            return new GraphQueryRows([], [], sw.Elapsed.TotalMilliseconds, "Only bounded read-only SELECT, WITH RECURSIVE, or KHOP queries are permitted.");
        }

        await using var conn = new SqliteConnection(PrepareDatabase(brain));
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = normalized;
        BindSqlParameters(cmd, parameters);
        return await ReadBoundedRowsAsync(cmd, limits.MaxRows, sw, ct).ConfigureAwait(false);
    }
}
