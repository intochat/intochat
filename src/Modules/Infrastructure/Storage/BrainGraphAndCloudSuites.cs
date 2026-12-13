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

/// <summary>
/// Port 2 (<see cref="IBrainGraphStore"/>): Graph A adapter over embedded <see cref="IRelateGraphs"/>
/// (<c>RelateDB</c> Cypher 25), keeping portable fallback edges in RAM when the native <c>librelate_ffi</c> binary is absent in unit tests.
/// </summary>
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

/// <summary>
/// Port 3 (<see cref="IBrainVectorStore"/>) external Qdrant adapter with transparent local <see cref="SlabBrainVectorStore"/> hybrid fallback.
/// </summary>
public sealed class QdrantBrainVectorStore(
    SlabBrainVectorStore localSlab,
    IQdrant? qdrant = null) : IBrainVectorStore
{
    public async ValueTask UpsertBatchAsync(
        BrainId brain,
        string collection,
        IReadOnlyList<VectorCompassEntry> entries,
        CancellationToken ct = default)
    {
        await localSlab.UpsertBatchAsync(brain, collection, entries, ct).ConfigureAwait(false);
        if (qdrant is null || entries.Count == 0)
        {
            return;
        }

        var dim = entries[0].Vector?.Length ?? 0;
        if (dim <= 0)
        {
            return;
        }

        await qdrant.EnsureCollectionAsync(collection, dim, ct).ConfigureAwait(false);
        var points = new List<QdrantPoint>(entries.Count);
        foreach (var e in entries)
        {
            if (e.Vector is not { Length: > 0 })
            {
                continue;
            }

            var payload = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["brainId"] = brain.Value,
                ["entryId"] = e.EntryId,
                ["kind"] = e.Kind,
                ["title"] = e.Title,
                ["text"] = e.Text,
                ["occurredAtUnixMs"] = e.OccurredAtUnixMs.ToString(CultureInfo.InvariantCulture),
            };
            if (e.Metadata is not null)
            {
                foreach (var (k, v) in e.Metadata)
                {
                    payload[k] = v;
                }
            }

            points.Add(new QdrantPoint(DeterministicPointGuid(brain.Value, collection, e.EntryId), e.Vector, payload));
        }

        if (points.Count > 0)
        {
            await qdrant.UpsertAsync(collection, [.. points], ct).ConfigureAwait(false);
        }
    }

    public async ValueTask<IReadOnlyList<VectorCompassHit>> SearchTopKAsync(
        BrainId brain,
        string? collection,
        ReadOnlyMemory<float> queryVector,
        string? lexicalQuery,
        VectorCompassFilter? filter,
        int topK,
        CancellationToken ct = default)
    {
        if (qdrant is not null && !string.IsNullOrWhiteSpace(collection) && !queryVector.IsEmpty)
        {
            var qFilter = new QdrantFilter(
                BrainId: brain.Value,
                Source: filter?.Kind,
                From: filter?.FromUnixMs is { } f ? DateTimeOffset.FromUnixTimeMilliseconds(f) : null,
                To: filter?.ToUnixMs is { } t ? DateTimeOffset.FromUnixTimeMilliseconds(t) : null);
            var qHits = await qdrant.SearchAsync(collection, queryVector.ToArray(), qFilter, topK, ct).ConfigureAwait(false);
            if (qHits.Length > 0)
            {
                return [.. qHits.Select(h => new VectorCompassHit(
                    h.Payload.GetValueOrDefault("entryId") ?? h.Id.ToString("N"),
                    collection,
                    h.Payload.GetValueOrDefault("kind") ?? "memory",
                    h.Payload.GetValueOrDefault("title") ?? string.Empty,
                    h.Payload.GetValueOrDefault("text") ?? string.Empty,
                    h.Score,
                    long.TryParse(h.Payload.GetValueOrDefault("occurredAtUnixMs"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ts) ? ts : 0L,
                    h.Payload))];
            }
        }

        return await localSlab.SearchTopKAsync(brain, collection, queryVector, lexicalQuery, filter, topK, ct).ConfigureAwait(false);
    }

    public async ValueTask InhibitEntryAsync(BrainId brain, string entryId, long inhibitedAtUnixMs, CancellationToken ct = default)
    {
        await localSlab.InhibitEntryAsync(brain, entryId, inhibitedAtUnixMs, ct).ConfigureAwait(false);
        if (qdrant is not null)
        {
            await qdrant.DeleteAsync("brain_episodic_summaries", new QdrantFilter(BrainId: brain.Value, MemoryId: entryId), ct).ConfigureAwait(false);
        }
    }

    private static Guid DeterministicPointGuid(string brainId, string collection, string entryId)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes($"{brainId}:{collection}:{entryId}"), hash);
        return new Guid(hash[..16]);
    }
}

/// <summary>
/// Port 1 (<see cref="IBrainStateStore"/>) Cloud/Server PostgreSQL implementation via <see cref="NpgsqlDataSource"/>.
/// </summary>
public sealed class PostgresBrainStateStore : IBrainStateStore, IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;
    private int _schemaReady;

    public PostgresBrainStateStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _dataSource = NpgsqlDataSource.Create(connectionString);
    }

    public async ValueTask<StoredStateRecord?> ReadRecordAsync(
        BrainId brain,
        string storeName,
        string ownerKey,
        string stateName,
        CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            SELECT payload, version, etag, state_type
            FROM brain_state_records
            WHERE brain_id = @b AND store_name = @s AND owner_key = @o AND state_name = @n;
            """, conn);
        cmd.Parameters.AddWithValue("b", brain.Value ?? "system");
        cmd.Parameters.AddWithValue("s", storeName);
        cmd.Parameters.AddWithValue("o", ownerKey);
        cmd.Parameters.AddWithValue("n", stateName);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        var bytes = (byte[])reader.GetValue(0);
        var ver = reader.GetInt64(1);
        var etag = reader.GetString(2);
        var st = reader.IsDBNull(3) ? null : reader.GetString(3);
        return new StoredStateRecord(bytes, ver, st, new BrainRecordStamp(true, ver, etag));
    }

    public async ValueTask<BrainRecordStamp> WriteRecordAsync(
        BrainId brain,
        string storeName,
        string ownerKey,
        string stateName,
        ReadOnlyMemory<byte> payload,
        string? stateType,
        BrainRecordStamp expected,
        CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        long currentVersion = 0;
        string? currentEtag = null;
        var exists = false;
        await using (var sel = new NpgsqlCommand("""
            SELECT version, etag FROM brain_state_records
            WHERE brain_id = @b AND store_name = @s AND owner_key = @o AND state_name = @n
            FOR UPDATE;
            """, conn, tx))
        {
            sel.Parameters.AddWithValue("b", brain.Value ?? "system");
            sel.Parameters.AddWithValue("s", storeName);
            sel.Parameters.AddWithValue("o", ownerKey);
            sel.Parameters.AddWithValue("n", stateName);
            await using var r = await sel.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                exists = true;
                currentVersion = r.GetInt64(0);
                currentEtag = r.GetString(1);
            }
        }

        if (!string.Equals(expected.ETag, "*", StringComparison.Ordinal))
        {
            if (!expected.Exists && expected.ETag is null && exists)
            {
                throw new InconsistentStateException($"State '{ownerKey}/{stateName}' already exists.", currentEtag ?? string.Empty, string.Empty);
            }

            if ((expected.Exists || expected.ETag is not null) && (!exists || !string.Equals(currentEtag, expected.ETag, StringComparison.Ordinal)))
            {
                throw new InconsistentStateException($"ETag mismatch on '{ownerKey}/{stateName}'.", currentEtag ?? string.Empty, expected.ETag ?? string.Empty);
            }
        }

        var nextVer = exists ? currentVersion + 1 : 1;
        var nextEtag = nextVer.ToString(CultureInfo.InvariantCulture);

        await using (var ups = new NpgsqlCommand("""
            INSERT INTO brain_state_records (brain_id, store_name, owner_key, state_name, payload, version, etag, state_type, updated_unix_ms)
            VALUES (@b, @s, @o, @n, @p, @v, @e, @t, @u)
            ON CONFLICT (brain_id, store_name, owner_key, state_name) DO UPDATE SET
                payload = EXCLUDED.payload,
                version = EXCLUDED.version,
                etag = EXCLUDED.etag,
                state_type = EXCLUDED.state_type,
                updated_unix_ms = EXCLUDED.updated_unix_ms;
            """, conn, tx))
        {
            ups.Parameters.AddWithValue("b", brain.Value ?? "system");
            ups.Parameters.AddWithValue("s", storeName);
            ups.Parameters.AddWithValue("o", ownerKey);
            ups.Parameters.AddWithValue("n", stateName);
            ups.Parameters.AddWithValue("p", payload.ToArray());
            ups.Parameters.AddWithValue("v", nextVer);
            ups.Parameters.AddWithValue("e", nextEtag);
            ups.Parameters.AddWithValue("t", (object?)stateType ?? DBNull.Value);
            ups.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await ups.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new BrainRecordStamp(true, nextVer, nextEtag);
    }

    public async ValueTask<BrainRecordStamp> ClearRecordAsync(
        BrainId brain,
        string storeName,
        string ownerKey,
        string stateName,
        BrainRecordStamp expected,
        CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            DELETE FROM brain_state_records
            WHERE brain_id = @b AND store_name = @s AND owner_key = @o AND state_name = @n;
            """, conn);
        cmd.Parameters.AddWithValue("b", brain.Value ?? "system");
        cmd.Parameters.AddWithValue("s", storeName);
        cmd.Parameters.AddWithValue("o", ownerKey);
        cmd.Parameters.AddWithValue("n", stateName);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return new BrainRecordStamp(false, 0, null);
    }

    public async ValueTask AppendWalSegmentAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> segmentBytes, CancellationToken ct = default)
    {
        if (segmentBytes.IsEmpty)
        {
            return;
        }

        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO brain_wal_segments (brain_id, journal_key, segment_bytes, created_unix_ms)
            VALUES (@b, @k, @p, @u);
            """, conn);
        cmd.Parameters.AddWithValue("b", brain.Value ?? "system");
        cmd.Parameters.AddWithValue("k", $"{grainType}/{grainKey}");
        cmd.Parameters.AddWithValue("p", segmentBytes.ToArray());
        cmd.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadWalSegmentsAsync(
        BrainId brain,
        string grainType,
        string grainKey,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            SELECT segment_bytes FROM brain_wal_segments
            WHERE brain_id = @b AND journal_key = @k
            ORDER BY seq ASC;
            """, conn);
        cmd.Parameters.AddWithValue("b", brain.Value ?? "system");
        cmd.Parameters.AddWithValue("k", $"{grainType}/{grainKey}");
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            yield return (byte[])r.GetValue(0);
        }
    }

    public async ValueTask ReplaceWalSnapshotAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> compactedSnapshot, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var key = $"{grainType}/{grainKey}";
        await using (var del = new NpgsqlCommand("DELETE FROM brain_wal_segments WHERE brain_id = @b AND journal_key = @k;", conn, tx))
        {
            del.Parameters.AddWithValue("b", brain.Value ?? "system");
            del.Parameters.AddWithValue("k", key);
            await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        if (!compactedSnapshot.IsEmpty)
        {
            await using var ins = new NpgsqlCommand("INSERT INTO brain_wal_segments (brain_id, journal_key, segment_bytes, created_unix_ms) VALUES (@b, @k, @p, @u);", conn, tx);
            ins.Parameters.AddWithValue("b", brain.Value ?? "system");
            ins.Parameters.AddWithValue("k", key);
            ins.Parameters.AddWithValue("p", compactedSnapshot.ToArray());
            ins.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<(string Name, byte[] Payload)>> ReadKeyRingAsync(string scope, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("SELECT friendly_name, payload FROM brain_key_ring WHERE scope = @s ORDER BY id ASC;", conn);
        cmd.Parameters.AddWithValue("s", scope);
        var list = new List<(string, byte[])>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add((r.GetString(0), (byte[])r.GetValue(1)));
        }

        return list;
    }

    public async ValueTask WriteKeyRingEntryAsync(string scope, string friendlyName, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("INSERT INTO brain_key_ring (scope, friendly_name, payload, created_unix_ms) VALUES (@s, @n, @p, @u);", conn);
        cmd.Parameters.AddWithValue("s", scope);
        cmd.Parameters.AddWithValue("n", friendlyName ?? string.Empty);
        cmd.Parameters.AddWithValue("p", payload.ToArray());
        cmd.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();

    private async ValueTask EnsureSchemaAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _schemaReady) == 1)
        {
            return;
        }

        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS brain_state_records (
                brain_id TEXT NOT NULL,
                store_name TEXT NOT NULL,
                owner_key TEXT NOT NULL,
                state_name TEXT NOT NULL,
                payload BYTEA NOT NULL,
                version BIGINT NOT NULL,
                etag TEXT NOT NULL,
                state_type TEXT NULL,
                updated_unix_ms BIGINT NOT NULL,
                PRIMARY KEY (brain_id, store_name, owner_key, state_name)
            );
            CREATE TABLE IF NOT EXISTS brain_wal_segments (
                seq BIGSERIAL PRIMARY KEY,
                brain_id TEXT NOT NULL,
                journal_key TEXT NOT NULL,
                segment_bytes BYTEA NOT NULL,
                created_unix_ms BIGINT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_brain_wal_key ON brain_wal_segments(brain_id, journal_key, seq);
            CREATE TABLE IF NOT EXISTS brain_key_ring (
                id BIGSERIAL PRIMARY KEY,
                scope TEXT NOT NULL,
                friendly_name TEXT NOT NULL,
                payload BYTEA NOT NULL,
                created_unix_ms BIGINT NOT NULL
            );
            """, conn);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        Interlocked.Exchange(ref _schemaReady, 1);
    }
}

/// <summary>
/// Cloud/Self-Hosted 4-port <see cref="IBrainStorageSuite"/> binding PostgreSQL (<see cref="PostgresBrainStateStore"/>),
/// <see cref="RelateDbBrainGraphStore"/>, and <see cref="QdrantBrainVectorStore"/> (or SIMD slab fallback).
/// </summary>
public sealed class CloudPostgresStorageSuite(string postgresConnectionString, SovereignHome scratchHome) : IBrainStorageSuite
{
    public string Name => "CloudPostgres";

    public bool IsVolatile => false;

    public void Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(scratchHome);
        services.Replace(ServiceDescriptor.Singleton<IBrainStateStore>(_ => new PostgresBrainStateStore(postgresConnectionString)));
        services.TryAddSingleton(sp => new SlabBrainVectorStore(scratchHome));
        services.Replace(ServiceDescriptor.Singleton<IBrainVectorStore>(sp =>
            new QdrantBrainVectorStore(sp.GetRequiredService<SlabBrainVectorStore>(), sp.GetService<IQdrant>())));
        services.Replace(ServiceDescriptor.Singleton<IBrainCasStore>(_ => new SealedCasBlobStore(scratchHome)));
        services.TryAddSingleton<IBrainGraphStore, RelateDbBrainGraphStore>();
    }
}
