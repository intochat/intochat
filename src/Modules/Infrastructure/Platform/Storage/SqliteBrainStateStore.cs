using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Host.Storage;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class SovereignStorageJsonContext : JsonSerializerContext;

public sealed partial class SqliteBrainStateStore : IBrainStateStore, ISyncKeyRingStore, IDisposable
{
    private const string SealAccount = "sovereign-vault";
    private const string KeyRingSealContextPrefix = "IntoChatOS.KeyRing.v1:";
    private const string WalSealContextPrefix = "IntoChatOS.JournalWal.v1:";

    private readonly SovereignHome _home;
    private readonly IMasterKeyCustody? _custody;
    private readonly ConcurrentDictionary<string, SqliteConnection> _inMemoryHolders = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _initializedDbs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _writeGates = new(StringComparer.Ordinal);
    private bool _disposed;

    public SqliteBrainStateStore(SovereignHome home, IMasterKeyCustody? custody = null)
    {
        _home = home ?? throw new ArgumentNullException(nameof(home));
        _custody = custody;
    }

    public SovereignHome Home => _home;

    internal string SystemConnectionString
    {
        get
        {
            var cs = _home.SystemSqliteConnectionString;
            EnsureSchema(cs);
            return cs;
        }
    }

    internal SemaphoreSlim SystemWriteGate => GetGate(_home.SystemSqliteConnectionString);

    public ValueTask<StoredStateRecord?> ReadRecordAsync(
        BrainId brain,
        string storeName,
        string ownerKey,
        string stateName,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateName);
        ct.ThrowIfCancellationRequested();

        var connStr = PrepareBrainDatabase(brain);
        return SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            connStr,
            "SELECT payload, version, etag, state_type FROM state_records WHERE store_name = $store AND owner_key = $owner AND state_name = $state;",
            static reader =>
            {
                var version = reader.GetInt64(1);
                var etag = reader.GetString(2);
                var stateType = reader.IsDBNull(3) ? null : reader.GetString(3);
                return new StoredStateRecord((byte[])reader.GetValue(0), version, stateType, new BrainRecordStamp(true, version, etag));
            },
            ct,
            ("$store", storeName),
            ("$owner", ownerKey),
            ("$state", stateName));
    }

    public ValueTask<BrainRecordStamp> WriteRecordAsync(
        BrainId brain, string storeName, string ownerKey, string stateName, ReadOnlyMemory<byte> payload, string? stateType, BrainRecordStamp expected, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateName);
        ct.ThrowIfCancellationRequested();
        var connStr = PrepareBrainDatabase(brain);
        return SqliteConnectionHelper.WithTransactionAsync(connStr, GetGate(connStr), async (conn, tx) =>
        {
            var current = await ReadStampInTxAsync(conn, tx, storeName, ownerKey, stateName, ct).ConfigureAwait(false);
            SqlStateStoreHelpers.ValidateOptimisticStamp(ownerKey, stateName, current, expected);
            var (nextVersion, nextEtag) = SqlStateStoreHelpers.NextStamp(current);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn, tx,
                "INSERT INTO state_records (store_name, owner_key, state_name, payload, version, etag, state_type, updated_unix_ms) VALUES ($store, $owner, $state, $payload, $version, $etag, $type, $now) ON CONFLICT(store_name, owner_key, state_name) DO UPDATE SET payload = excluded.payload, version = excluded.version, etag = excluded.etag, state_type = excluded.state_type, updated_unix_ms = excluded.updated_unix_ms;",
                ct, ("$store", storeName), ("$owner", ownerKey), ("$state", stateName), ("$payload", payload.ToArray()),
                ("$version", nextVersion), ("$etag", nextEtag), ("$type", stateType), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
            return new BrainRecordStamp(true, nextVersion, nextEtag);
        }, ct);
    }

    public ValueTask<BrainRecordStamp> ClearRecordAsync(
        BrainId brain, string storeName, string ownerKey, string stateName, BrainRecordStamp expected, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateName);
        ct.ThrowIfCancellationRequested();
        var connStr = PrepareBrainDatabase(brain);
        return SqliteConnectionHelper.WithTransactionAsync(connStr, GetGate(connStr), async (conn, tx) =>
        {
            var current = await ReadStampInTxAsync(conn, tx, storeName, ownerKey, stateName, ct).ConfigureAwait(false);
            if (expected.Exists || expected.ETag is not null) { SqlStateStoreHelpers.ValidateOptimisticStamp(ownerKey, stateName, current, expected); }
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn, tx, "DELETE FROM state_records WHERE store_name = $store AND owner_key = $owner AND state_name = $state;",
                ct, ("$store", storeName), ("$owner", ownerKey), ("$state", stateName)).ConfigureAwait(false);
            return new BrainRecordStamp(false, 0, null);
        }, ct);
    }

    public async ValueTask AppendWalSegmentAsync(
        BrainId brain,
        string grainType,
        string grainKey,
        ReadOnlyMemory<byte> segmentBytes,
        CancellationToken ct = default)
    {
        if (segmentBytes.IsEmpty)
        {
            return;
        }

        var journalKey = SqlStateStoreHelpers.ComposeJournalKey(grainType, grainKey);
        var connStr = PrepareBrainDatabase(brain);
        await SqliteConnectionHelper.WithGateAsync(GetGate(connStr), async () =>
        {
            var stored = SealWalIfConfigured(journalKey, segmentBytes.Span);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                "INSERT INTO journal_wal_segments (journal_id, segment_bytes, created_unix_ms) VALUES ($id, $bytes, $now);",
                ct,
                ("$id", journalKey),
                ("$bytes", stored),
                ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadWalSegmentsAsync(
        BrainId brain,
        string grainType,
        string grainKey,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var journalKey = SqlStateStoreHelpers.ComposeJournalKey(grainType, grainKey);
        var connStr = PrepareBrainDatabase(brain);

        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = SqliteConnectionHelper.CreateCommand(
            conn,
            "SELECT segment_bytes FROM journal_wal_segments WHERE journal_id = $id ORDER BY seq ASC;",
            tx: null,
            [("$id", journalKey)]);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            yield return UnsealWalIfConfigured(journalKey, (byte[])reader.GetValue(0));
        }
    }

    public ValueTask ReplaceWalSnapshotAsync(
        BrainId brain,
        string grainType,
        string grainKey,
        ReadOnlyMemory<byte> compactedSnapshot,
        CancellationToken ct = default)
    {
        var journalKey = SqlStateStoreHelpers.ComposeJournalKey(grainType, grainKey);
        var connStr = PrepareBrainDatabase(brain);
        return SqliteConnectionHelper.WithTransactionAsync(connStr, GetGate(connStr), async (conn, tx) =>
        {
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx, "DELETE FROM journal_wal_segments WHERE journal_id = $id;", ct, ("$id", journalKey)).ConfigureAwait(false);
            if (!compactedSnapshot.IsEmpty)
            {
                var stored = SealWalIfConfigured(journalKey, compactedSnapshot.Span);
                _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                    conn,
                    tx,
                    "INSERT INTO journal_wal_segments (journal_id, segment_bytes, created_unix_ms) VALUES ($id, $bytes, $now);",
                    ct,
                    ("$id", journalKey),
                    ("$bytes", stored),
                    ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
            }
        }, ct);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var (_, holder) in _inMemoryHolders)
        {
            holder.Dispose();
        }

        _inMemoryHolders.Clear();
    }

    internal static BrainId InferBrainFromGrainKey(string rawKey)
        => SqlStateStoreHelpers.InferBrainFromGrainKey(rawKey);

    internal static BrainId InferBrainFromJournalKey(string rawJournalKey)
        => SqlStateStoreHelpers.InferBrainFromJournalKey(rawJournalKey);
}
