using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.State;
using Npgsql;

namespace IntoChat.Modules.Infrastructure.Storage;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class PostgresGraphJsonContext : JsonSerializerContext;

public sealed class PostgresBrainGraphStore(NpgsqlDataSource dataSource) : IBrainGraphStore
{
    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS brain_graph_nodes (
            brain_id TEXT NOT NULL,
            node_id TEXT NOT NULL,
            labels_json TEXT NOT NULL,
            props_json TEXT NOT NULL,
            updated_unix_ms BIGINT NOT NULL,
            PRIMARY KEY (brain_id, node_id)
        );
        CREATE TABLE IF NOT EXISTS brain_graph_edges (
            brain_id TEXT NOT NULL,
            from_node_id TEXT NOT NULL,
            rel_type TEXT NOT NULL,
            to_node_id TEXT NOT NULL,
            weight REAL NOT NULL,
            updated_unix_ms BIGINT NOT NULL,
            PRIMARY KEY (brain_id, from_node_id, rel_type, to_node_id)
        );
        CREATE INDEX IF NOT EXISTS ix_brain_graph_edges_from ON brain_graph_edges (brain_id, from_node_id);
        """;

    private int _schemaReady;

    public async ValueTask UpsertGraphBatchAsync(
        BrainId brain, IReadOnlyList<GraphNodeRecord> nodes, IReadOnlyList<GraphEdgeRecord> edges, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        var brainKey = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        foreach (var node in nodes) { await UpsertNodeAsync(conn, tx, brainKey, node, ct).ConfigureAwait(false); }
        foreach (var edge in edges) { await UpsertEdgeAsync(conn, tx, brainKey, edge, ct).ConfigureAwait(false); }
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask<GraphQueryRows> QueryAsync(
        BrainId brain, string query, IReadOnlyDictionary<string, object?>? parameters, GraphQueryLimits limits, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentNullException.ThrowIfNull(limits);
        var sw = Stopwatch.StartNew();
        var edges = await LoadWorkingEdgesAsync(brain, Math.Clamp(limits.MaxRows, 1, 1024), ct).ConfigureAwait(false);
        var rows = edges.Select(static e => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["fromId"] = e.FromNodeId,
            ["toId"] = e.ToNodeId,
            ["relType"] = e.RelationshipType,
            ["weight"] = (double)e.Weight,
            ["updatedUnixMs"] = e.UpdatedAtUnixMs,
        }).ToArray();
        return new GraphQueryRows(["fromId", "toId", "relType", "weight", "updatedUnixMs"], rows, sw.Elapsed.TotalMilliseconds);
    }

    public async ValueTask<IReadOnlyList<GraphEdgeRecord>> LoadWorkingEdgesAsync(BrainId brain, int maxEdges, CancellationToken ct = default)
    {
        if (maxEdges <= 0) { return []; }
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        var brainKey = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "SELECT from_node_id, to_node_id, rel_type, weight, updated_unix_ms FROM brain_graph_edges WHERE brain_id = @b ORDER BY updated_unix_ms DESC LIMIT @lim;",
            conn);
        _ = cmd.Parameters.AddWithValue("b", brainKey);
        _ = cmd.Parameters.AddWithValue("lim", maxEdges);
        var list = new List<GraphEdgeRecord>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new GraphEdgeRecord(r.GetString(0), r.GetString(1), r.GetString(2), r.GetFloat(3), r.GetInt64(4)));
        }
        return list;
    }

    public async ValueTask<IReadOnlyList<GraphEdgeRecord>> TraverseKHopAsync(
        BrainId brain, string startNodeId, int maxHops = 2, int maxEdges = 256, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startNodeId);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        var brainKey = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            WITH RECURSIVE walk(from_node_id, to_node_id, rel_type, weight, updated_unix_ms, depth) AS (
                SELECT from_node_id, to_node_id, rel_type, weight, updated_unix_ms, 1
                FROM brain_graph_edges
                WHERE brain_id = @b AND from_node_id = @start
                UNION ALL
                SELECT e.from_node_id, e.to_node_id, e.rel_type, e.weight, e.updated_unix_ms, w.depth + 1
                FROM brain_graph_edges e
                INNER JOIN walk w ON e.brain_id = @b AND e.from_node_id = w.to_node_id
                WHERE w.depth < @hops
            )
            SELECT DISTINCT from_node_id, to_node_id, rel_type, weight, updated_unix_ms
            FROM walk
            LIMIT @lim;
            """,
            conn);
        _ = cmd.Parameters.AddWithValue("b", brainKey);
        _ = cmd.Parameters.AddWithValue("start", startNodeId);
        _ = cmd.Parameters.AddWithValue("hops", Math.Clamp(maxHops, 1, 6));
        _ = cmd.Parameters.AddWithValue("lim", Math.Clamp(maxEdges, 1, 1024));
        var list = new List<GraphEdgeRecord>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new GraphEdgeRecord(r.GetString(0), r.GetString(1), r.GetString(2), r.GetFloat(3), r.GetInt64(4)));
        }
        return list;
    }

    private static async ValueTask UpsertNodeAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string brainKey, GraphNodeRecord node, CancellationToken ct)
    {
        var labelsJson = JsonSerializer.Serialize([.. node.Labels], PostgresGraphJsonContext.Default.StringArray);
        var props = node.Properties?.ToDictionary(static kv => kv.Key, static kv => kv.Value?.ToString() ?? string.Empty, StringComparer.Ordinal) ?? [];
        var propsJson = JsonSerializer.Serialize(props, PostgresGraphJsonContext.Default.DictionaryStringString);
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO brain_graph_nodes (brain_id, node_id, labels_json, props_json, updated_unix_ms) VALUES (@b, @id, @l, @p, @u) ON CONFLICT (brain_id, node_id) DO UPDATE SET labels_json = EXCLUDED.labels_json, props_json = EXCLUDED.props_json, updated_unix_ms = EXCLUDED.updated_unix_ms;",
            conn, tx);
        _ = cmd.Parameters.AddWithValue("b", brainKey);
        _ = cmd.Parameters.AddWithValue("id", node.NodeId);
        _ = cmd.Parameters.AddWithValue("l", labelsJson);
        _ = cmd.Parameters.AddWithValue("p", propsJson);
        _ = cmd.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async ValueTask UpsertEdgeAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string brainKey, GraphEdgeRecord edge, CancellationToken ct)
    {
        var rel = string.IsNullOrWhiteSpace(edge.RelationshipType) ? "RESONATES_WITH" : edge.RelationshipType;
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO brain_graph_edges (brain_id, from_node_id, rel_type, to_node_id, weight, updated_unix_ms) VALUES (@b, @f, @r, @t, @w, @u) ON CONFLICT (brain_id, from_node_id, rel_type, to_node_id) DO UPDATE SET weight = EXCLUDED.weight, updated_unix_ms = EXCLUDED.updated_unix_ms;",
            conn, tx);
        _ = cmd.Parameters.AddWithValue("b", brainKey);
        _ = cmd.Parameters.AddWithValue("f", edge.FromNodeId);
        _ = cmd.Parameters.AddWithValue("r", rel);
        _ = cmd.Parameters.AddWithValue("t", edge.ToNodeId);
        _ = cmd.Parameters.AddWithValue("w", edge.Weight);
        _ = cmd.Parameters.AddWithValue("u", edge.UpdatedAtUnixMs);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private readonly SemaphoreSlim _schemaGate = new(1, 1);

    private async ValueTask EnsureSchemaAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _schemaReady) == 1) { return; }
        await _schemaGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _schemaReady) == 1) { return; }
            await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(SchemaSql, conn);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _schemaReady, 1);
        }
        finally
        {
            _ = _schemaGate.Release();
        }
    }
}
