using System.Runtime.CompilerServices;
using IntoChat.Host.Storage;
using IntoChat.State;
using Npgsql;

namespace IntoChat.Modules.Infrastructure.Storage;

public sealed partial class PostgresBrainStateStore : IBrainStateStore, ISyncKeyRingStore, IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly bool _ownsDataSource;
    private int _schemaReady;

    public PostgresBrainStateStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _dataSource = NpgsqlDataSource.Create(connectionString);
        _ownsDataSource = true;
    }

    public PostgresBrainStateStore(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
        _ownsDataSource = false;
    }

    public async ValueTask<StoredStateRecord?> ReadRecordAsync(
        BrainId brain, string storeName, string ownerKey, string stateName, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("SELECT payload, version, etag, state_type FROM brain_state_records WHERE brain_id = @b AND store_name = @s AND owner_key = @o AND state_name = @n;", conn);
        AddRecordKeyParams(cmd, brain, storeName, ownerKey, stateName);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) { return null; }
        var ver = reader.GetInt64(1);
        return new StoredStateRecord((byte[])reader.GetValue(0), ver, reader.IsDBNull(3) ? null : reader.GetString(3), new BrainRecordStamp(true, ver, reader.GetString(2)));
    }

    public async ValueTask<BrainRecordStamp> WriteRecordAsync(
        BrainId brain, string storeName, string ownerKey, string stateName, ReadOnlyMemory<byte> payload, string? stateType, BrainRecordStamp expected, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var current = await ReadStampForUpdateAsync(conn, tx, brain, storeName, ownerKey, stateName, ct).ConfigureAwait(false);
        SqlStateStoreHelpers.ValidateOptimisticStamp(ownerKey, stateName, current, expected);
        var (nextVer, nextEtag) = SqlStateStoreHelpers.NextStamp(current);
        await UpsertStateRecordAsync(conn, tx, brain, storeName, ownerKey, stateName, payload, stateType, nextVer, nextEtag, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new BrainRecordStamp(true, nextVer, nextEtag);
    }

    public async ValueTask<BrainRecordStamp> ClearRecordAsync(
        BrainId brain, string storeName, string ownerKey, string stateName, BrainRecordStamp expected, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var current = await ReadStampForUpdateAsync(conn, tx, brain, storeName, ownerKey, stateName, ct).ConfigureAwait(false);
        if (expected.Exists || expected.ETag is not null) { SqlStateStoreHelpers.ValidateOptimisticStamp(ownerKey, stateName, current, expected); }
        await using var cmd = new NpgsqlCommand("DELETE FROM brain_state_records WHERE brain_id = @b AND store_name = @s AND owner_key = @o AND state_name = @n;", conn, tx);
        AddRecordKeyParams(cmd, brain, storeName, ownerKey, stateName);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new BrainRecordStamp(false, 0, null);
    }

    public async ValueTask AppendWalSegmentAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> segmentBytes, CancellationToken ct = default)
    {
        if (segmentBytes.IsEmpty) { return; }
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("INSERT INTO brain_wal_segments (brain_id, journal_key, segment_bytes, created_unix_ms) VALUES (@b, @k, @p, @u);", conn);
        _ = cmd.Parameters.AddWithValue("b", brain.Value ?? "system");
        _ = cmd.Parameters.AddWithValue("k", $"{grainType}/{grainKey}");
        _ = cmd.Parameters.AddWithValue("p", segmentBytes.ToArray());
        _ = cmd.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadWalSegmentsAsync(
        BrainId brain, string grainType, string grainKey, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("SELECT segment_bytes FROM brain_wal_segments WHERE brain_id = @b AND journal_key = @k ORDER BY seq ASC;", conn);
        _ = cmd.Parameters.AddWithValue("b", brain.Value ?? "system");
        _ = cmd.Parameters.AddWithValue("k", $"{grainType}/{grainKey}");
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false)) { yield return (byte[])r.GetValue(0); }
    }

    public async ValueTask ReplaceWalSnapshotAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> compactedSnapshot, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        var key = $"{grainType}/{grainKey}";
        await using (var del = new NpgsqlCommand("DELETE FROM brain_wal_segments WHERE brain_id = @b AND journal_key = @k;", conn, tx))
        {
            _ = del.Parameters.AddWithValue("b", brain.Value ?? "system");
            _ = del.Parameters.AddWithValue("k", key);
            _ = await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        if (!compactedSnapshot.IsEmpty)
        {
            await using var ins = new NpgsqlCommand("INSERT INTO brain_wal_segments (brain_id, journal_key, segment_bytes, created_unix_ms) VALUES (@b, @k, @p, @u);", conn, tx);
            _ = ins.Parameters.AddWithValue("b", brain.Value ?? "system");
            _ = ins.Parameters.AddWithValue("k", key);
            _ = ins.Parameters.AddWithValue("p", compactedSnapshot.ToArray());
            _ = ins.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            _ = await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => _ownsDataSource ? _dataSource.DisposeAsync() : ValueTask.CompletedTask;
}
