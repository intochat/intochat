using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Ambystech.Relate.Data;
using IntoChat.Sdk.Data;
using IntoChat.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using RelateDb.Software.Relate.Contracts;

namespace RelateDb.Software.Relate.Internal;

/// <summary>
/// Real embedded <c>Ambystech.Relate</c> <c>.rl</c> Cypher 25 graph store using Native-AOT-safe
/// ADO.NET (<see cref="RelateDbConnection"/> / <see cref="RelateDbCommand"/>) serialized per brain.
/// </summary>
internal sealed class RelateNativeStore(
    IOptions<RelateOptions> options,
    IConfiguration configuration) : IGraphStore
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);

    public string BackendName => RelateOptions.BackendRelateRl;

    public async Task<GraphQueryResult> QueryReadAsync(
        BrainId brain,
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        int maxRows,
        CancellationToken ct = default)
    {
        CypherReadOnlyGuard.EnsureReadOnly(cypher);
        var start = Stopwatch.GetTimestamp();
        var gate = GetGate(brain);
        await gate.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection(brain);
            using var cmd = new RelateDbCommand(cypher, conn);
            BindParameters(cmd, parameters);

            var rows = new List<Dictionary<string, string?>>();
            var columns = Array.Empty<string>();
            var limit = Math.Clamp(maxRows, 1, 10_000);

            using var reader = cmd.ExecuteReader();
            columns = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                columns[i] = reader.GetName(i);
            }

            while (rows.Count < limit && reader.Read())
            {
                var row = new Dictionary<string, string?>(StringComparer.Ordinal);
                for (var i = 0; i < columns.Length; i++)
                {
                    row[columns[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i)?.ToString();
                }

                rows.Add(row);
            }

            var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            RecordQueryMetric(elapsedMs);
            return new GraphQueryResult(columns, rows.ToArray(), 0, 0, elapsedMs);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<GraphQueryResult> MutateAsync(
        BrainId brain,
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        var start = Stopwatch.GetTimestamp();
        var gate = GetGate(brain);
        await gate.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection(brain);
            using var cmd = new RelateDbCommand(cypher, conn);
            BindParameters(cmd, parameters);
            var changes = cmd.ExecuteNonQuery();
            var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            RecordQueryMetric(elapsedMs);
            var created = changes > 0 ? changes : 0L;
            return new GraphQueryResult([], [], created, 0, elapsedMs);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<GraphQueryResult> UpsertNodeAsync(
        BrainId brain,
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties,
        CancellationToken ct = default)
    {
        var start = Stopwatch.GetTimestamp();
        var safeLabel = SanitizeIdentifier(label, "Node");
        var safeKeyProp = SanitizeIdentifier(keyProperty, "id");
        var id = $"{label}:{keyValue}";
        var props = BuildProperties(keyProperty, keyValue, properties);
        var propsJson = JsonSerializer.Serialize(props, RelateGraphPropsJsonContext.Default.DictionaryStringString);

        var gate = GetGate(brain);
        await gate.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection(brain);

            var existed = NodeExists(conn, safeLabel, id);
            using var cmd = new RelateDbCommand(
                $"MERGE (n:{safeLabel} {{ __id: $id }}) SET n.__label = $rawLabel, n.__props = $propsJson, n.{safeKeyProp} = $keyVal",
                conn);
            cmd.Parameters.AddWithValue("id", id);
            cmd.Parameters.AddWithValue("rawLabel", label);
            cmd.Parameters.AddWithValue("propsJson", propsJson);
            cmd.Parameters.AddWithValue("keyVal", keyValue?.ToString() ?? string.Empty);
            cmd.ExecuteNonQuery();

            var created = existed ? 0L : 1L;
            var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            RecordQueryMetric(elapsedMs);
            return new GraphQueryResult(["id"], [props], created, 0, elapsedMs);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<GraphQueryResult> UpsertRelationshipAsync(
        BrainId brain,
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties,
        CancellationToken ct = default)
    {
        var start = Stopwatch.GetTimestamp();
        var safeFromLabel = SanitizeIdentifier(fromLabel, "Node");
        var safeToLabel = SanitizeIdentifier(toLabel, "Node");
        var safeRelType = SanitizeIdentifier(relationshipType, "RELATED_TO");
        var fromId = $"{fromLabel}:{fromKeyValue}";
        var toId = $"{toLabel}:{toKeyValue}";
        var edgeId = $"{fromId}-[{relationshipType}]->{toId}";
        var fromPropsJson = JsonSerializer.Serialize(
            BuildProperties(fromKeyProperty, fromKeyValue, null),
            RelateGraphPropsJsonContext.Default.DictionaryStringString);
        var toPropsJson = JsonSerializer.Serialize(
            BuildProperties(toKeyProperty, toKeyValue, null),
            RelateGraphPropsJsonContext.Default.DictionaryStringString);
        var edgePropsJson = JsonSerializer.Serialize(
            BuildProperties("type", relationshipType, properties),
            RelateGraphPropsJsonContext.Default.DictionaryStringString);

        var gate = GetGate(brain);
        await gate.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection(brain);

            using (var fromCmd = new RelateDbCommand(
                $"MERGE (a:{safeFromLabel} {{ __id: $id }}) ON CREATE SET a.__label = $lbl, a.__props = $props",
                conn))
            {
                fromCmd.Parameters.AddWithValue("id", fromId);
                fromCmd.Parameters.AddWithValue("lbl", fromLabel);
                fromCmd.Parameters.AddWithValue("props", fromPropsJson);
                fromCmd.ExecuteNonQuery();
            }

            using (var toCmd = new RelateDbCommand(
                $"MERGE (b:{safeToLabel} {{ __id: $id }}) ON CREATE SET b.__label = $lbl, b.__props = $props",
                conn))
            {
                toCmd.Parameters.AddWithValue("id", toId);
                toCmd.Parameters.AddWithValue("lbl", toLabel);
                toCmd.Parameters.AddWithValue("props", toPropsJson);
                toCmd.ExecuteNonQuery();
            }

            var existed = EdgeExists(conn, safeRelType, edgeId);
            using (var relCmd = new RelateDbCommand(
                $"MATCH (a:{safeFromLabel} {{ __id: $fromId }}), (b:{safeToLabel} {{ __id: $toId }}) MERGE (a)-[r:{safeRelType} {{ __id: $edgeId }}]->(b) SET r.__type = $rawType, r.__props = $props",
                conn))
            {
                relCmd.Parameters.AddWithValue("fromId", fromId);
                relCmd.Parameters.AddWithValue("toId", toId);
                relCmd.Parameters.AddWithValue("edgeId", edgeId);
                relCmd.Parameters.AddWithValue("rawType", relationshipType);
                relCmd.Parameters.AddWithValue("props", edgePropsJson);
                relCmd.ExecuteNonQuery();
            }

            var created = existed ? 0L : 1L;
            var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            RecordQueryMetric(elapsedMs);
            return new GraphQueryResult([], [], 0, created, elapsedMs);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<GraphSnapshot> SnapshotAsync(
        BrainId brain,
        int maxNodes,
        int maxRelationships,
        CancellationToken ct = default)
    {
        var start = Stopwatch.GetTimestamp();
        var gate = GetGate(brain);
        await gate.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection(brain);
            var nodes = new List<GraphNodeDto>();
            var nodeLimit = Math.Clamp(maxNodes, 1, 10_000);
            using (var nodeCmd = new RelateDbCommand(
                $"MATCH (n) RETURN n.__id AS id, n.__label AS lbl, n.__props AS props LIMIT {nodeLimit}",
                conn))
            using (var reader = nodeCmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.IsDBNull(0) ? Guid.NewGuid().ToString("N") : reader.GetValue(0)?.ToString() ?? string.Empty;
                    var lbl = reader.IsDBNull(1) ? "Node" : reader.GetValue(1)?.ToString() ?? "Node";
                    var propsJson = reader.IsDBNull(2) ? null : reader.GetValue(2)?.ToString();
                    var props = DeserializeProps(propsJson);
                    nodes.Add(new GraphNodeDto(id, [lbl], props));
                }
            }

            var edges = new List<GraphEdgeDto>();
            var relLimit = Math.Clamp(maxRelationships, 1, 10_000);
            using (var edgeCmd = new RelateDbCommand(
                $"MATCH (a)-[r]->(b) RETURN r.__id AS id, type(r) AS relType, a.__id AS fromId, b.__id AS toId LIMIT {relLimit}",
                conn))
            using (var reader = edgeCmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.IsDBNull(0) ? Guid.NewGuid().ToString("N") : reader.GetValue(0)?.ToString() ?? string.Empty;
                    var relType = reader.IsDBNull(1) ? "RELATED_TO" : reader.GetValue(1)?.ToString() ?? "RELATED_TO";
                    var fromId = reader.IsDBNull(2) ? string.Empty : reader.GetValue(2)?.ToString() ?? string.Empty;
                    var toId = reader.IsDBNull(3) ? string.Empty : reader.GetValue(3)?.ToString() ?? string.Empty;
                    edges.Add(new GraphEdgeDto(id, relType, fromId, toId));
                }
            }

            RecordQueryMetric(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            return new GraphSnapshot(nodes.ToArray(), edges.ToArray());
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<string[]> ExpandNeighborIdsAsync(
        BrainId brain,
        string memoryId,
        int kHops,
        CancellationToken ct = default)
    {
        var start = Stopwatch.GetTimestamp();
        var clampedHops = Math.Clamp(kHops, 1, 8);
        var startId = $"Zettel:{memoryId}";
        var gate = GetGate(brain);
        await gate.WaitAsync(ct);
        try
        {
            using var conn = OpenConnection(brain);
            using var cmd = new RelateDbCommand(
                $"MATCH (s:Zettel {{ __id: $startId }})-[*1..{clampedHops}]->(m) RETURN DISTINCT m.__id AS id",
                conn);
            cmd.Parameters.AddWithValue("startId", startId);

            var results = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (reader.IsDBNull(0))
                {
                    continue;
                }

                var raw = reader.GetValue(0)?.ToString();
                if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw, startId, StringComparison.Ordinal))
                {
                    continue;
                }

                results.Add(raw.StartsWith("Zettel:", StringComparison.Ordinal) ? raw["Zettel:".Length..] : raw);
            }

            RecordQueryMetric(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            return results.ToArray();
        }
        finally
        {
            gate.Release();
        }
    }

    public Task FlushCheckpointAsync(BrainId brain, CancellationToken ct = default)
        => Task.CompletedTask;

    public ValueTask DisposeAsync()
    {
        foreach (var gate in _locks.Values)
        {
            gate.Dispose();
        }

        _locks.Clear();
        return ValueTask.CompletedTask;
    }

    internal string ResolveDatabaseFilePath(BrainId brain)
    {
        var dir = options.Value.StorageDirectory;
        if (string.IsNullOrWhiteSpace(dir))
        {
            var home = configuration["IntoChatOS:Home"];
            if (string.IsNullOrWhiteSpace(home))
            {
                home = Environment.GetEnvironmentVariable("INTOCHAT_HOME");
            }

            if (string.IsNullOrWhiteSpace(home))
            {
                home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
            }

            dir = Path.Combine(Path.GetFullPath(home.Trim()), "state", "graphs");
        }

        Directory.CreateDirectory(dir);
        var safeBrain = SanitizeIdentifier(brain.Value, "owner");
        return Path.Combine(dir, $"{safeBrain}.rl");
    }

    private RelateDbConnection OpenConnection(BrainId brain)
    {
        var path = ResolveDatabaseFilePath(brain);
        var conn = new RelateDbConnection($"Data Source={path}");
        conn.Open();
        return conn;
    }

    private SemaphoreSlim GetGate(BrainId brain)
        => _locks.GetOrAdd(brain.Value, static _ => new SemaphoreSlim(1, 1));

    private static bool NodeExists(RelateDbConnection conn, string safeLabel, string id)
    {
        using var cmd = new RelateDbCommand($"MATCH (n:{safeLabel} {{ __id: $id }}) RETURN n.__id LIMIT 1", conn);
        cmd.Parameters.AddWithValue("id", id);
        return cmd.ExecuteScalar() is not null;
    }

    private static bool EdgeExists(RelateDbConnection conn, string safeRelType, string edgeId)
    {
        using var cmd = new RelateDbCommand($"MATCH ()-[r:{safeRelType} {{ __id: $id }}]->() RETURN r.__id LIMIT 1", conn);
        cmd.Parameters.AddWithValue("id", edgeId);
        return cmd.ExecuteScalar() is not null;
    }

    private static void BindParameters(RelateDbCommand cmd, IReadOnlyDictionary<string, object?>? parameters)
    {
        if (parameters is null)
        {
            return;
        }

        foreach (var (key, value) in parameters)
        {
            cmd.Parameters.AddWithValue(key, value ?? DBNull.Value);
        }
    }

    private static Dictionary<string, string?> BuildProperties(
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties)
    {
        var dict = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [keyProperty] = keyValue?.ToString(),
        };
        if (properties is not null)
        {
            foreach (var (k, v) in properties)
            {
                dict[k] = v?.ToString();
            }
        }

        return dict;
    }

    private static Dictionary<string, string?> DeserializeProps(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string?>(StringComparer.Ordinal);
        }

        try
        {
            return JsonSerializer.Deserialize(json, RelateGraphPropsJsonContext.Default.DictionaryStringString)
                ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string?>(StringComparer.Ordinal);
        }
    }

    private static string SanitizeIdentifier(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch == '_')
            {
                sb.Append(ch);
            }
            else
            {
                sb.Append('_');
            }
        }

        if (sb.Length == 0 || char.IsAsciiDigit(sb[0]))
        {
            sb.Insert(0, '_');
        }

        return sb.ToString();
    }

    private void RecordQueryMetric(double elapsedMs)
        => IntoChatTelemetry.GraphQueryMs.Record(elapsedMs, new KeyValuePair<string, object?>("backend", BackendName));
}
