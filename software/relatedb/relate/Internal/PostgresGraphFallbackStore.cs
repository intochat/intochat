using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using IntoChat.Sdk.Data;
using IntoChat.Telemetry;
using Microsoft.Extensions.Configuration;
using Npgsql;
using RelateDb.Software.Relate.Contracts;

namespace RelateDb.Software.Relate.Internal;

/// <summary>
/// Universal PostgreSQL / <c>pgrust</c> recursive CTE graph fallback store for RIDs where
/// native <c>Ambystech.Relate</c> is unavailable (with an in-memory fallback when no Postgres
/// connection string is configured in isolated unit tests).
/// </summary>
internal sealed class PostgresGraphFallbackStore(
    IConfiguration configuration,
    NpgsqlDataSource? dataSource = null,
    TimeProvider? clock = null) : IGraphStore
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly NpgsqlDataSource? _ownedDataSource = ResolveOwnedDataSource(configuration, dataSource);
    private readonly NpgsqlDataSource? _dataSource = dataSource ?? ResolveOwnedDataSource(configuration, null);
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private volatile bool _initialized;

    // In-memory fallback used only when neither NpgsqlDataSource nor a Postgres connection string is configured.
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, GraphNodeDto>> _memNodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, GraphEdgeDto>> _memEdges = new(StringComparer.OrdinalIgnoreCase);

    public string BackendName => RelateOptions.BackendPostgresCte;

    public async Task<GraphQueryResult> QueryReadAsync(
        BrainId brain,
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        int maxRows,
        CancellationToken ct = default)
    {
        CypherReadOnlyGuard.EnsureReadOnly(cypher);
        _ = parameters;
        var start = Stopwatch.GetTimestamp();
        var limit = Math.Clamp(maxRows, 1, 10_000);

        if (_dataSource is not null)
        {
            await EnsureInitializedAsync(ct);
            await using var conn = await _dataSource.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT node_id, props_json
                FROM relate_graph_nodes
                WHERE brain_id = @brain
                ORDER BY node_id
                LIMIT @lim
                """;
            cmd.Parameters.AddWithValue("brain", brain.Value);
            cmd.Parameters.AddWithValue("lim", limit);

            var rows = new List<Dictionary<string, string?>>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var id = reader.GetString(0);
                var props = DeserializeProps(reader.GetString(1));
                props["id"] = id;
                rows.Add(props);
            }

            var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            RecordQueryMetric(elapsedMs);
            return new GraphQueryResult(["id"], rows.ToArray(), 0, 0, elapsedMs);
        }

        var memNodes = _memNodes.GetOrAdd(brain.Value, static _ => new ConcurrentDictionary<string, GraphNodeDto>(StringComparer.Ordinal));
        var memRows = memNodes.Values
            .Take(limit)
            .Select(n => new Dictionary<string, string?>(n.Properties, StringComparer.Ordinal) { ["id"] = n.Id })
            .ToArray();
        var memElapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        RecordQueryMetric(memElapsed);
        return new GraphQueryResult(["id"], memRows, 0, 0, memElapsed);
    }

    public Task<GraphQueryResult> MutateAsync(
        BrainId brain,
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        _ = brain;
        _ = parameters;
        RecordQueryMetric(0.1);
        return Task.FromResult(new GraphQueryResult([], [], 0, 0, 0.1));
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
        var id = $"{label}:{keyValue}";
        var props = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [keyProperty] = keyValue?.ToString(),
        };
        if (properties is not null)
        {
            foreach (var (k, v) in properties)
            {
                props[k] = v?.ToString();
            }
        }

        var propsJson = JsonSerializer.Serialize(props, RelateGraphPropsJsonContext.Default.DictionaryStringString);
        long created;

        if (_dataSource is not null)
        {
            await EnsureInitializedAsync(ct);
            await using var conn = await _dataSource.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO relate_graph_nodes (brain_id, node_id, label, props_json, updated_utc)
                VALUES (@brain, @id, @label, @props, @updated)
                ON CONFLICT (brain_id, node_id) DO UPDATE SET
                    label = EXCLUDED.label,
                    props_json = EXCLUDED.props_json,
                    updated_utc = EXCLUDED.updated_utc
                """;
            cmd.Parameters.AddWithValue("brain", brain.Value);
            cmd.Parameters.AddWithValue("id", id);
            cmd.Parameters.AddWithValue("label", label);
            cmd.Parameters.AddWithValue("props", propsJson);
            cmd.Parameters.AddWithValue("updated", _clock.GetUtcNow());
            await cmd.ExecuteNonQueryAsync(ct);
            created = 1;
        }
        else
        {
            var bucket = _memNodes.GetOrAdd(brain.Value, static _ => new ConcurrentDictionary<string, GraphNodeDto>(StringComparer.Ordinal));
            created = bucket.ContainsKey(id) ? 0L : 1L;
            bucket[id] = new GraphNodeDto(id, [label], props);
        }

        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        RecordQueryMetric(elapsedMs);
        return new GraphQueryResult(["id"], [props], created, 0, elapsedMs);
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
        var fromId = $"{fromLabel}:{fromKeyValue}";
        var toId = $"{toLabel}:{toKeyValue}";
        var edgeId = $"{fromId}-[{relationshipType}]->{toId}";
        var props = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (properties is not null)
        {
            foreach (var (k, v) in properties)
            {
                props[k] = v?.ToString();
            }
        }

        var propsJson = JsonSerializer.Serialize(props, RelateGraphPropsJsonContext.Default.DictionaryStringString);
        long created;

        if (_dataSource is not null)
        {
            await UpsertNodeAsync(brain, fromLabel, fromKeyProperty, fromKeyValue, null, ct);
            await UpsertNodeAsync(brain, toLabel, toKeyProperty, toKeyValue, null, ct);

            await using var conn = await _dataSource.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO relate_graph_edges (brain_id, edge_id, rel_type, from_id, to_id, props_json, updated_utc)
                VALUES (@brain, @id, @relType, @fromId, @toId, @props, @updated)
                ON CONFLICT (brain_id, edge_id) DO UPDATE SET
                    props_json = EXCLUDED.props_json,
                    updated_utc = EXCLUDED.updated_utc
                """;
            cmd.Parameters.AddWithValue("brain", brain.Value);
            cmd.Parameters.AddWithValue("id", edgeId);
            cmd.Parameters.AddWithValue("relType", relationshipType);
            cmd.Parameters.AddWithValue("fromId", fromId);
            cmd.Parameters.AddWithValue("toId", toId);
            cmd.Parameters.AddWithValue("props", propsJson);
            cmd.Parameters.AddWithValue("updated", _clock.GetUtcNow());
            await cmd.ExecuteNonQueryAsync(ct);
            created = 1;
        }
        else
        {
            var nodes = _memNodes.GetOrAdd(brain.Value, static _ => new ConcurrentDictionary<string, GraphNodeDto>(StringComparer.Ordinal));
            nodes.TryAdd(fromId, new GraphNodeDto(fromId, [fromLabel], new Dictionary<string, string?>(StringComparer.Ordinal) { [fromKeyProperty] = fromKeyValue?.ToString() }));
            nodes.TryAdd(toId, new GraphNodeDto(toId, [toLabel], new Dictionary<string, string?>(StringComparer.Ordinal) { [toKeyProperty] = toKeyValue?.ToString() }));

            var edges = _memEdges.GetOrAdd(brain.Value, static _ => new ConcurrentDictionary<string, GraphEdgeDto>(StringComparer.Ordinal));
            created = edges.ContainsKey(edgeId) ? 0L : 1L;
            edges[edgeId] = new GraphEdgeDto(edgeId, relationshipType, fromId, toId);
        }

        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        RecordQueryMetric(elapsedMs);
        return new GraphQueryResult([], [], 0, created, elapsedMs);
    }

    public async Task<GraphSnapshot> SnapshotAsync(
        BrainId brain,
        int maxNodes,
        int maxRelationships,
        CancellationToken ct = default)
    {
        var nodeLimit = Math.Clamp(maxNodes, 1, 10_000);
        var edgeLimit = Math.Clamp(maxRelationships, 1, 10_000);

        if (_dataSource is not null)
        {
            await EnsureInitializedAsync(ct);
            await using var conn = await _dataSource.OpenConnectionAsync(ct);

            var nodes = new List<GraphNodeDto>();
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT node_id, label, props_json FROM relate_graph_nodes WHERE brain_id = @brain LIMIT @lim";
                cmd.Parameters.AddWithValue("brain", brain.Value);
                cmd.Parameters.AddWithValue("lim", nodeLimit);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    nodes.Add(new GraphNodeDto(reader.GetString(0), [reader.GetString(1)], DeserializeProps(reader.GetString(2))));
                }
            }

            var edges = new List<GraphEdgeDto>();
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT edge_id, rel_type, from_id, to_id FROM relate_graph_edges WHERE brain_id = @brain LIMIT @lim";
                cmd.Parameters.AddWithValue("brain", brain.Value);
                cmd.Parameters.AddWithValue("lim", edgeLimit);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    edges.Add(new GraphEdgeDto(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
                }
            }

            return new GraphSnapshot(nodes.ToArray(), edges.ToArray());
        }

        var memNodes = _memNodes.GetOrAdd(brain.Value, static _ => new ConcurrentDictionary<string, GraphNodeDto>(StringComparer.Ordinal));
        var memEdges = _memEdges.GetOrAdd(brain.Value, static _ => new ConcurrentDictionary<string, GraphEdgeDto>(StringComparer.Ordinal));
        return new GraphSnapshot(
            memNodes.Values.Take(nodeLimit).ToArray(),
            memEdges.Values.Take(edgeLimit).ToArray());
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

        if (_dataSource is not null)
        {
            await EnsureInitializedAsync(ct);
            await using var conn = await _dataSource.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                WITH RECURSIVE graph_walk (node_id, depth) AS (
                    SELECT to_id, 1
                    FROM relate_graph_edges
                    WHERE brain_id = @brain AND from_id = @startId
                    UNION
                    SELECT e.to_id, w.depth + 1
                    FROM relate_graph_edges e
                    INNER JOIN graph_walk w ON e.from_id = w.node_id
                    WHERE e.brain_id = @brain AND w.depth < @maxDepth
                )
                SELECT DISTINCT node_id FROM graph_walk WHERE node_id <> @startId
                """;
            cmd.Parameters.AddWithValue("brain", brain.Value);
            cmd.Parameters.AddWithValue("startId", startId);
            cmd.Parameters.AddWithValue("maxDepth", clampedHops);

            var results = new List<string>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var raw = reader.GetString(0);
                results.Add(raw.StartsWith("Zettel:", StringComparison.Ordinal) ? raw["Zettel:".Length..] : raw);
            }

            RecordQueryMetric(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            return results.ToArray();
        }

        var edges = _memEdges.GetOrAdd(brain.Value, static _ => new ConcurrentDictionary<string, GraphEdgeDto>(StringComparer.Ordinal));
        var visited = new HashSet<string>(StringComparer.Ordinal) { startId };
        var frontier = new Queue<(string Id, int Depth)>();
        frontier.Enqueue((startId, 0));
        var memResults = new List<string>();

        while (frontier.Count > 0)
        {
            var (current, depth) = frontier.Dequeue();
            if (depth >= clampedHops)
            {
                continue;
            }

            foreach (var edge in edges.Values.Where(e => string.Equals(e.FromId, current, StringComparison.Ordinal)))
            {
                if (visited.Add(edge.ToId))
                {
                    memResults.Add(edge.ToId.StartsWith("Zettel:", StringComparison.Ordinal) ? edge.ToId["Zettel:".Length..] : edge.ToId);
                    frontier.Enqueue((edge.ToId, depth + 1));
                }
            }
        }

        RecordQueryMetric(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        return memResults.ToArray();
    }

    public Task FlushCheckpointAsync(BrainId brain, CancellationToken ct = default)
        => Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_ownedDataSource is not null)
        {
            await _ownedDataSource.DisposeAsync();
        }

        _initGate.Dispose();
    }

    private async Task EnsureInitializedAsync(CancellationToken ct)
    {
        if (_initialized || _dataSource is null)
        {
            return;
        }

        await _initGate.WaitAsync(ct);
        try
        {
            if (_initialized)
            {
                return;
            }

            await using var conn = await _dataSource.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS relate_graph_nodes (
                    brain_id TEXT NOT NULL,
                    node_id TEXT NOT NULL,
                    label TEXT NOT NULL,
                    props_json TEXT NOT NULL,
                    updated_utc TIMESTAMPTZ NOT NULL,
                    PRIMARY KEY (brain_id, node_id)
                );
                CREATE TABLE IF NOT EXISTS relate_graph_edges (
                    brain_id TEXT NOT NULL,
                    edge_id TEXT NOT NULL,
                    rel_type TEXT NOT NULL,
                    from_id TEXT NOT NULL,
                    to_id TEXT NOT NULL,
                    props_json TEXT NOT NULL,
                    updated_utc TIMESTAMPTZ NOT NULL,
                    PRIMARY KEY (brain_id, edge_id)
                );
                CREATE INDEX IF NOT EXISTS ix_relate_edges_from ON relate_graph_edges (brain_id, from_id, rel_type);
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    private static NpgsqlDataSource? ResolveOwnedDataSource(IConfiguration configuration, NpgsqlDataSource? injected)
    {
        if (injected is not null)
        {
            return null;
        }

        var cs = configuration["IntoChatOS:Software:postgres:postgres:ConnectionString"]
            ?? configuration.GetConnectionString("intochat-db")
            ?? configuration.GetConnectionString("postgres");
        return string.IsNullOrWhiteSpace(cs) ? null : NpgsqlDataSource.Create(cs);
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

    private void RecordQueryMetric(double elapsedMs)
        => IntoChatTelemetry.GraphQueryMs.Record(elapsedMs, new KeyValuePair<string, object?>("backend", BackendName));
}
