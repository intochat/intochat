using IntoChat.State;
using Npgsql;

namespace IntoChat.Modules.Infrastructure.Storage;

public sealed partial class PostgresBrainStateStore
{
    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS brain_state_records (brain_id TEXT NOT NULL, store_name TEXT NOT NULL, owner_key TEXT NOT NULL, state_name TEXT NOT NULL, payload BYTEA NOT NULL, version BIGINT NOT NULL, etag TEXT NOT NULL, state_type TEXT NULL, updated_unix_ms BIGINT NOT NULL, PRIMARY KEY (brain_id, store_name, owner_key, state_name));
        CREATE TABLE IF NOT EXISTS brain_wal_segments (seq BIGSERIAL PRIMARY KEY, brain_id TEXT NOT NULL, journal_key TEXT NOT NULL, segment_bytes BYTEA NOT NULL, created_unix_ms BIGINT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_brain_wal_key ON brain_wal_segments(brain_id, journal_key, seq);
        CREATE TABLE IF NOT EXISTS brain_key_ring (id BIGSERIAL PRIMARY KEY, scope TEXT NOT NULL, friendly_name TEXT NOT NULL, payload BYTEA NOT NULL, created_unix_ms BIGINT NOT NULL);
        """;

    public IReadOnlyList<(string Name, byte[] Payload)> ReadKeyRingSync(string scope)
    {
        EnsureSchemaSync();
        using var conn = _dataSource.OpenConnection();
        using var cmd = new NpgsqlCommand("SELECT friendly_name, payload FROM brain_key_ring WHERE scope = @s ORDER BY id ASC;", conn);
        _ = cmd.Parameters.AddWithValue("s", scope);
        var list = new List<(string, byte[])>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) { list.Add((r.GetString(0), (byte[])r.GetValue(1))); }
        return list;
    }

    public void WriteKeyRingEntrySync(string scope, string friendlyName, ReadOnlyMemory<byte> payload)
    {
        EnsureSchemaSync();
        using var conn = _dataSource.OpenConnection();
        using var cmd = new NpgsqlCommand("INSERT INTO brain_key_ring (scope, friendly_name, payload, created_unix_ms) VALUES (@s, @n, @p, @u);", conn);
        _ = cmd.Parameters.AddWithValue("s", scope);
        _ = cmd.Parameters.AddWithValue("n", friendlyName ?? string.Empty);
        _ = cmd.Parameters.AddWithValue("p", payload.ToArray());
        _ = cmd.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _ = cmd.ExecuteNonQuery();
    }

    public async ValueTask<IReadOnlyList<(string Name, byte[] Payload)>> ReadKeyRingAsync(string scope, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("SELECT friendly_name, payload FROM brain_key_ring WHERE scope = @s ORDER BY id ASC;", conn);
        _ = cmd.Parameters.AddWithValue("s", scope);
        var list = new List<(string, byte[])>();
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false)) { list.Add((r.GetString(0), (byte[])r.GetValue(1))); }
        return list;
    }

    public async ValueTask WriteKeyRingEntryAsync(string scope, string friendlyName, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("INSERT INTO brain_key_ring (scope, friendly_name, payload, created_unix_ms) VALUES (@s, @n, @p, @u);", conn);
        _ = cmd.Parameters.AddWithValue("s", scope);
        _ = cmd.Parameters.AddWithValue("n", friendlyName ?? string.Empty);
        _ = cmd.Parameters.AddWithValue("p", payload.ToArray());
        _ = cmd.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async ValueTask<BrainRecordStamp> ReadStampForUpdateAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, BrainId brain, string storeName, string ownerKey, string stateName, CancellationToken ct)
    {
        await using var sel = new NpgsqlCommand("SELECT version, etag FROM brain_state_records WHERE brain_id = @b AND store_name = @s AND owner_key = @o AND state_name = @n FOR UPDATE;", conn, tx);
        AddRecordKeyParams(sel, brain, storeName, ownerKey, stateName);
        await using var r = await sel.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? new BrainRecordStamp(true, r.GetInt64(0), r.GetString(1)) : new BrainRecordStamp(false, 0, null);
    }

    private static async ValueTask UpsertStateRecordAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, BrainId brain, string storeName, string ownerKey, string stateName,
        ReadOnlyMemory<byte> payload, string? stateType, long nextVer, string nextEtag, CancellationToken ct)
    {
        await using var ups = new NpgsqlCommand("INSERT INTO brain_state_records (brain_id, store_name, owner_key, state_name, payload, version, etag, state_type, updated_unix_ms) VALUES (@b, @s, @o, @n, @p, @v, @e, @t, @u) ON CONFLICT (brain_id, store_name, owner_key, state_name) DO UPDATE SET payload = EXCLUDED.payload, version = EXCLUDED.version, etag = EXCLUDED.etag, state_type = EXCLUDED.state_type, updated_unix_ms = EXCLUDED.updated_unix_ms;", conn, tx);
        AddRecordKeyParams(ups, brain, storeName, ownerKey, stateName);
        _ = ups.Parameters.AddWithValue("p", payload.ToArray());
        _ = ups.Parameters.AddWithValue("v", nextVer);
        _ = ups.Parameters.AddWithValue("e", nextEtag);
        _ = ups.Parameters.AddWithValue("t", (object?)stateType ?? DBNull.Value);
        _ = ups.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _ = await ups.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void AddRecordKeyParams(NpgsqlCommand cmd, BrainId brain, string storeName, string ownerKey, string stateName)
    {
        _ = cmd.Parameters.AddWithValue("b", brain.Value ?? "system");
        _ = cmd.Parameters.AddWithValue("s", storeName);
        _ = cmd.Parameters.AddWithValue("o", ownerKey);
        _ = cmd.Parameters.AddWithValue("n", stateName);
    }

    private readonly SemaphoreSlim _schemaGate = new(1, 1);

    private async ValueTask EnsureSchemaAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _schemaReady) == 1) { return; }
        await _schemaGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _schemaReady) == 1) { return; }
            await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(SchemaSql, conn);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _schemaReady, 1);
        }
        finally
        {
            _ = _schemaGate.Release();
        }
    }

    private void EnsureSchemaSync()
    {
        if (Volatile.Read(ref _schemaReady) == 1) { return; }
        _schemaGate.Wait();
        try
        {
            if (Volatile.Read(ref _schemaReady) == 1) { return; }
            using var conn = _dataSource.OpenConnection();
            using var cmd = new NpgsqlCommand(SchemaSql, conn);
            _ = cmd.ExecuteNonQuery();
            Volatile.Write(ref _schemaReady, 1);
        }
        finally
        {
            _ = _schemaGate.Release();
        }
    }
}
