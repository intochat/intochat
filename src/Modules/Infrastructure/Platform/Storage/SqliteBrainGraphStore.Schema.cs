using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.Infrastructure.Storage;

public sealed partial class SqliteBrainGraphStore
{
    private static async ValueTask<GraphQueryRows> ReadBoundedRowsAsync(SqliteCommand cmd, int maxRows, Stopwatch sw, CancellationToken ct)
    {
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var cols = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        while (rows.Count < maxRows && await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var row = new Dictionary<string, object?>(cols.Length, StringComparer.Ordinal);
            for (var i = 0; i < cols.Length; i++) { row[cols[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i); }
            rows.Add(row);
        }

        return new GraphQueryRows(cols, rows, sw.Elapsed.TotalMilliseconds);
    }

    private static void BindSqlParameters(SqliteCommand cmd, IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is null) { return; }
        foreach (var (key, value) in parameters)
        {
            var name = key.StartsWith('$') || key.StartsWith('@') ? key : "$" + key;
            _ = cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
    }

    private static async ValueTask UpsertNodesInTxAsync(
        SqliteConnection conn, SqliteTransaction tx, IReadOnlyList<GraphNodeRecord> nodes, long nowMs, CancellationToken ct)
    {
        foreach (var node in nodes)
        {
            var labels = node.Labels.Count > 0 ? [.. node.Labels] : new[] { "Concept" };
            var labelsJson = JsonSerializer.Serialize(labels, SqliteGraphJsonContext.Default.StringArray);
            var propsJson = SerializeProperties(node.Properties);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn, tx,
                "INSERT INTO graph_nodes (node_id, labels_json, properties_json, updated_unix_ms) VALUES ($id, $labels, $props, $now) ON CONFLICT(node_id) DO UPDATE SET labels_json = excluded.labels_json, properties_json = excluded.properties_json, updated_unix_ms = excluded.updated_unix_ms;",
                ct, ("$id", node.NodeId), ("$labels", labelsJson), ("$props", propsJson), ("$now", nowMs)).ConfigureAwait(false);
            foreach (var label in labels.Where(static l => !string.IsNullOrWhiteSpace(l)))
            {
                _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                    conn, tx, "INSERT OR IGNORE INTO graph_node_labels (node_id, label) VALUES ($id, $label);",
                    ct, ("$id", node.NodeId), ("$label", label)).ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask UpsertEdgesInTxAsync(
        SqliteConnection conn, SqliteTransaction tx, IReadOnlyList<GraphEdgeRecord> edges, CancellationToken ct)
    {
        foreach (var edge in edges)
        {
            var relType = string.IsNullOrWhiteSpace(edge.RelationshipType) ? "RESONATES_WITH" : edge.RelationshipType;
            var propsJson = SerializeProperties(edge.Properties);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn, tx,
                "INSERT INTO graph_edges (from_node_id, rel_type, to_node_id, weight, updated_unix_ms, properties_json) VALUES ($from, $rel, $to, $w, $ts, $props) ON CONFLICT(from_node_id, rel_type, to_node_id) DO UPDATE SET weight = excluded.weight, updated_unix_ms = excluded.updated_unix_ms, properties_json = excluded.properties_json;",
                ct, ("$from", edge.FromNodeId), ("$rel", relType), ("$to", edge.ToNodeId), ("$w", (double)edge.Weight), ("$ts", edge.UpdatedAtUnixMs), ("$props", propsJson)).ConfigureAwait(false);
        }
    }

    private string PrepareDatabase(BrainId brain)
    {
        var id = SqlStateStoreHelpers.NormalizeBrainId(brain);
        var connStr = string.Equals(id, "system", StringComparison.OrdinalIgnoreCase) ? _home.SystemSqliteConnectionString : _home.BrainSqliteConnectionString(id);
        if (_initializedDbs.ContainsKey(connStr)) { return connStr; }

        var gate = GetGate(connStr);
        gate.Wait();
        try { if (!_initializedDbs.ContainsKey(connStr)) { InitializeSchema(connStr); _initializedDbs[connStr] = true; } }
        finally { _ = gate.Release(); }
        return connStr;
    }

    private void InitializeSchema(string connStr)
    {
        if (_home.IsInMemory) { _ = _inMemoryHolders.GetOrAdd(connStr, static cs => { var c = new SqliteConnection(cs); c.Open(); return c; }); }
        else if (Path.GetDirectoryName(new SqliteConnectionStringBuilder(connStr).DataSource) is { Length: > 0 } dir) { _ = Directory.CreateDirectory(dir); }

        using var conn = new SqliteConnection(connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            PRAGMA journal_mode = {(_home.IsInMemory ? "MEMORY" : "WAL")};
            PRAGMA synchronous = NORMAL;
            PRAGMA busy_timeout = 5000;
            CREATE TABLE IF NOT EXISTS graph_nodes (node_id TEXT PRIMARY KEY, labels_json TEXT NOT NULL, properties_json TEXT NOT NULL, updated_unix_ms INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS graph_node_labels (node_id TEXT NOT NULL, label TEXT NOT NULL, PRIMARY KEY (node_id, label));
            CREATE INDEX IF NOT EXISTS ix_graph_node_labels_label ON graph_node_labels(label, node_id);
            CREATE TABLE IF NOT EXISTS graph_edges (from_node_id TEXT NOT NULL, rel_type TEXT NOT NULL, to_node_id TEXT NOT NULL, weight REAL NOT NULL, updated_unix_ms INTEGER NOT NULL, properties_json TEXT NOT NULL, PRIMARY KEY (from_node_id, rel_type, to_node_id));
            CREATE INDEX IF NOT EXISTS ix_graph_edges_to ON graph_edges(to_node_id, rel_type);
            CREATE INDEX IF NOT EXISTS ix_graph_edges_updated ON graph_edges(updated_unix_ms DESC);
            """;
        _ = cmd.ExecuteNonQuery();
    }

    private SemaphoreSlim GetGate(string connStr) => _writeGates.GetOrAdd(connStr, static _ => new SemaphoreSlim(1, 1));

    private static GraphEdgeRecord MapEdgeRecord(SqliteDataReader reader)
        => new(reader.GetString(0), reader.GetString(1), reader.GetString(2), (float)reader.GetDouble(3), reader.GetInt64(4), DeserializeProperties(reader.IsDBNull(5) ? "{}" : reader.GetString(5)));

    private static string SerializeProperties(IReadOnlyDictionary<string, object?>? properties)
    {
        if (properties is null || properties.Count == 0) { return "{}"; }
        var dict = new Dictionary<string, string?>(properties.Count, StringComparer.Ordinal);
        foreach (var (k, v) in properties) { dict[k] = v is null ? null : Convert.ToString(v, CultureInfo.InvariantCulture); }
        return JsonSerializer.Serialize(dict, SqliteGraphJsonContext.Default.DictionaryStringString);
    }

    private static IReadOnlyDictionary<string, object?>? DeserializeProperties(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "{}") { return null; }
        var raw = JsonSerializer.Deserialize(json, SqliteGraphJsonContext.Default.DictionaryStringString);
        if (raw is null || raw.Count == 0) { return null; }
        var result = new Dictionary<string, object?>(raw.Count, StringComparer.Ordinal);
        foreach (var (k, v) in raw) { result[k] = v; }
        return result;
    }
}
