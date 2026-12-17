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

