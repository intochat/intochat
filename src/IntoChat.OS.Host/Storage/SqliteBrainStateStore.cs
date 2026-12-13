using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using DigitalBrain;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Data.Sqlite;
using Orleans;
using Orleans.Journaling;
using Orleans.Runtime;
using Orleans.Serialization;
using Orleans.Storage;

namespace IntoChat.OS.Host.Storage;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class SovereignStorageJsonContext : JsonSerializerContext;

/// <summary>
/// Port 1 (<see cref="IBrainStateStore"/>): ACID SQLite WAL engine backing grain records,
/// append-only <see cref="Orleans.Journaling.IJournalStorageProvider"/> WAL segments, Orleans reminders,
/// and AEAD-sealed DataProtection XML keys under a single movable <see cref="SovereignHome"/> root
/// (or pure <c>Mode=Memory;Cache=Shared</c> in Amnesic RAM mode).
/// </summary>
public sealed class SqliteBrainStateStore : IBrainStateStore, IDisposable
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

    public async ValueTask<StoredStateRecord?> ReadRecordAsync(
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

        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);

        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT payload, version, etag, state_type
            FROM state_records
            WHERE store_name = $store AND owner_key = $owner AND state_name = $state;
            """;
        cmd.Parameters.AddWithValue("$store", storeName);
        cmd.Parameters.AddWithValue("$owner", ownerKey);
        cmd.Parameters.AddWithValue("$state", stateName);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        var rawPayload = (byte[])reader.GetValue(0);
        var version = reader.GetInt64(1);
        var etag = reader.GetString(2);
        var stateType = reader.IsDBNull(3) ? null : reader.GetString(3);
        return new StoredStateRecord(rawPayload, version, stateType, new BrainRecordStamp(true, version, etag));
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
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateName);
        ct.ThrowIfCancellationRequested();

        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);
        var gate = GetGate(connStr);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            var current = await ReadStampInTxAsync(conn, tx, storeName, ownerKey, stateName, ct).ConfigureAwait(false);
            ValidateOptimisticStamp(ownerKey, stateName, current, expected);

            var nextVersion = current.Exists ? current.Version + 1 : 1;
            var nextEtag = nextVersion.ToString(CultureInfo.InvariantCulture);

            await using var upsert = conn.CreateCommand();
            upsert.Transaction = tx;
            upsert.CommandText = """
                INSERT INTO state_records (store_name, owner_key, state_name, payload, version, etag, state_type, updated_unix_ms)
                VALUES ($store, $owner, $state, $payload, $version, $etag, $type, $now)
                ON CONFLICT(store_name, owner_key, state_name) DO UPDATE SET
                    payload = excluded.payload,
                    version = excluded.version,
                    etag = excluded.etag,
                    state_type = excluded.state_type,
                    updated_unix_ms = excluded.updated_unix_ms;
                """;
            upsert.Parameters.AddWithValue("$store", storeName);
            upsert.Parameters.AddWithValue("$owner", ownerKey);
            upsert.Parameters.AddWithValue("$state", stateName);
            upsert.Parameters.AddWithValue("$payload", payload.ToArray());
            upsert.Parameters.AddWithValue("$version", nextVersion);
            upsert.Parameters.AddWithValue("$etag", nextEtag);
            upsert.Parameters.AddWithValue("$type", (object?)stateType ?? DBNull.Value);
            upsert.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await upsert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return new BrainRecordStamp(true, nextVersion, nextEtag);
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask<BrainRecordStamp> ClearRecordAsync(
        BrainId brain,
        string storeName,
        string ownerKey,
        string stateName,
        BrainRecordStamp expected,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateName);
        ct.ThrowIfCancellationRequested();

        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);
        var gate = GetGate(connStr);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            var current = await ReadStampInTxAsync(conn, tx, storeName, ownerKey, stateName, ct).ConfigureAwait(false);
            if (expected.Exists || expected.ETag is not null)
            {
                ValidateOptimisticStamp(ownerKey, stateName, current, expected);
            }

            await using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = """
                DELETE FROM state_records
                WHERE store_name = $store AND owner_key = $owner AND state_name = $state;
                """;
            del.Parameters.AddWithValue("$store", storeName);
            del.Parameters.AddWithValue("$owner", ownerKey);
            del.Parameters.AddWithValue("$state", stateName);
            await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return new BrainRecordStamp(false, 0, null);
        }
        finally
        {
            gate.Release();
        }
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

        var journalKey = ComposeJournalKey(grainType, grainKey);
        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);
        var gate = GetGate(connStr);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var stored = SealWalIfConfigured(journalKey, segmentBytes.Span);
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO journal_wal_segments (journal_id, segment_bytes, created_unix_ms)
                VALUES ($id, $bytes, $now);
                """;
            cmd.Parameters.AddWithValue("$id", journalKey);
            cmd.Parameters.AddWithValue("$bytes", stored);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadWalSegmentsAsync(
        BrainId brain,
        string grainType,
        string grainKey,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var journalKey = ComposeJournalKey(grainType, grainKey);
        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);

        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT segment_bytes
            FROM journal_wal_segments
            WHERE journal_id = $id
            ORDER BY seq ASC;
            """;
        cmd.Parameters.AddWithValue("$id", journalKey);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var raw = (byte[])reader.GetValue(0);
            yield return UnsealWalIfConfigured(journalKey, raw);
        }
    }

    public async ValueTask ReplaceWalSnapshotAsync(
        BrainId brain,
        string grainType,
        string grainKey,
        ReadOnlyMemory<byte> compactedSnapshot,
        CancellationToken ct = default)
    {
        var journalKey = ComposeJournalKey(grainType, grainKey);
        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);
        var gate = GetGate(connStr);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            await using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM journal_wal_segments WHERE journal_id = $id;";
                del.Parameters.AddWithValue("$id", journalKey);
                await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (!compactedSnapshot.IsEmpty)
            {
                var stored = SealWalIfConfigured(journalKey, compactedSnapshot.Span);
                await using var ins = conn.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = """
                    INSERT INTO journal_wal_segments (journal_id, segment_bytes, created_unix_ms)
                    VALUES ($id, $bytes, $now);
                    """;
                ins.Parameters.AddWithValue("$id", journalKey);
                ins.Parameters.AddWithValue("$bytes", stored);
                ins.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask<IReadOnlyList<(string Name, byte[] Payload)>> ReadKeyRingAsync(string scope, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ct.ThrowIfCancellationRequested();

        var connStr = _home.SystemSqliteConnectionString;
        EnsureSchema(connStr);

        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT friendly_name, payload, is_sealed
            FROM key_ring
            WHERE scope = $scope
            ORDER BY id ASC;
            """;
        cmd.Parameters.AddWithValue("$scope", scope);

        var list = new List<(string Name, byte[] Payload)>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var friendlyName = reader.GetString(0);
            var bytes = (byte[])reader.GetValue(1);
            var isSealed = reader.GetInt64(2) != 0;
            if (isSealed)
            {
                if (_custody is null)
                {
                    continue;
                }

                try
                {
                    bytes = _custody.Unwrap(SealAccount, KeyRingSealContextPrefix + scope, bytes);
                }
                catch (CryptographicException)
                {
                    continue;
                }
            }

            list.Add((friendlyName, bytes));
        }

        return list;
    }

    public async ValueTask WriteKeyRingEntryAsync(
        string scope,
        string friendlyName,
        ReadOnlyMemory<byte> payload,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ct.ThrowIfCancellationRequested();

        var connStr = _home.SystemSqliteConnectionString;
        EnsureSchema(connStr);
        var gate = GetGate(connStr);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var raw = payload.ToArray();
            var isSealed = false;
            if (_custody is not null)
            {
                raw = _custody.Wrap(SealAccount, KeyRingSealContextPrefix + scope, raw);
                isSealed = true;
            }

            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO key_ring (scope, friendly_name, payload, is_sealed, created_unix_ms)
                VALUES ($scope, $name, $payload, $sealed, $now);
                """;
            cmd.Parameters.AddWithValue("$scope", scope);
            cmd.Parameters.AddWithValue("$name", friendlyName ?? string.Empty);
            cmd.Parameters.AddWithValue("$payload", raw);
            cmd.Parameters.AddWithValue("$sealed", isSealed ? 1 : 0);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    // ---- Journal Metadata & Catalog operations for Orleans.Journaling ----

    internal async ValueTask<bool> CreateJournalMetadataIfNotExistsAsync(
        JournalId journalId,
        string formatKey,
        IReadOnlyDictionary<string, string>? properties,
        CancellationToken ct)
    {
        var brain = InferBrainFromJournalId(journalId);
        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);
        var gate = GetGate(connStr);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            var propsJson = SerializeProps(properties);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT OR IGNORE INTO journal_wal_meta (journal_id, format_key, etag, properties_json, updated_unix_ms)
                VALUES ($id, $fmt, '1', $props, $now);
                """;
            cmd.Parameters.AddWithValue("$id", journalId.ToString());
            cmd.Parameters.AddWithValue("$fmt", formatKey ?? string.Empty);
            cmd.Parameters.AddWithValue("$props", propsJson);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            var inserted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return inserted > 0;
        }
        finally
        {
            gate.Release();
        }
    }

    internal async ValueTask<IJournalMetadata?> GetJournalMetadataAsync(JournalId journalId, CancellationToken ct)
    {
        var brain = InferBrainFromJournalId(journalId);
        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);

        await using var conn = new SqliteConnection(connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT format_key, etag, properties_json FROM journal_wal_meta WHERE journal_id = $id;";
        cmd.Parameters.AddWithValue("$id", journalId.ToString());
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        var fmt = reader.GetString(0);
        var etag = reader.GetString(1);
        var props = DeserializeProps(reader.GetString(2));
        return new JournalMetadata(fmt, etag, props);
    }

    internal async ValueTask<IJournalMetadata?> UpdateJournalMetadataAsync(
        JournalId journalId,
        IReadOnlyDictionary<string, string>? set,
        IEnumerable<string>? remove,
        string? expectedETag,
        CancellationToken ct)
    {
        var brain = InferBrainFromJournalId(journalId);
        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);
        var gate = GetGate(connStr);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            string fmt;
            string currentEtag;
            Dictionary<string, string> props;

            await using (var sel = conn.CreateCommand())
            {
                sel.Transaction = tx;
                sel.CommandText = "SELECT format_key, etag, properties_json FROM journal_wal_meta WHERE journal_id = $id;";
                sel.Parameters.AddWithValue("$id", journalId.ToString());
                await using var reader = await sel.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (!await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    return null;
                }

                fmt = reader.GetString(0);
                currentEtag = reader.GetString(1);
                props = new Dictionary<string, string>(DeserializeProps(reader.GetString(2)), StringComparer.Ordinal);
            }

            if (expectedETag is not null && !string.Equals(currentEtag, expectedETag, StringComparison.Ordinal))
            {
                return null;
            }

            if (remove is not null)
            {
                foreach (var k in remove)
                {
                    props.Remove(k);
                }
            }

            if (set is not null)
            {
                foreach (var (k, v) in set)
                {
                    props[k] = v;
                }
            }

            var nextEtagNum = long.TryParse(currentEtag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n + 1 : 2;
            var nextEtag = nextEtagNum.ToString(CultureInfo.InvariantCulture);
            var propsJson = SerializeProps(props);

            await using (var upd = conn.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText = """
                    UPDATE journal_wal_meta
                    SET etag = $etag, properties_json = $props, updated_unix_ms = $now
                    WHERE journal_id = $id;
                    """;
                upd.Parameters.AddWithValue("$etag", nextEtag);
                upd.Parameters.AddWithValue("$props", propsJson);
                upd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                upd.Parameters.AddWithValue("$id", journalId.ToString());
                await upd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return new JournalMetadata(fmt, nextEtag, props);
        }
        finally
        {
            gate.Release();
        }
    }

    internal async ValueTask DeleteJournalAsync(JournalId journalId, CancellationToken ct)
    {
        var brain = InferBrainFromJournalId(journalId);
        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);
        var gate = GetGate(connStr);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            foreach (var sql in (string[])[
                "DELETE FROM journal_wal_segments WHERE journal_id = $id;",
                "DELETE FROM journal_wal_meta WHERE journal_id = $id;"])
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("$id", journalId.ToString());
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    // ---- Reminders operations ----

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
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return new BrainId("system");
        }

        var slash = rawKey.IndexOf('/', StringComparison.Ordinal);
        var pipe = rawKey.IndexOf('|', StringComparison.Ordinal);
        var splitAt = slash > 0 && pipe > 0 ? Math.Min(slash, pipe) : Math.Max(slash, pipe);
        if (splitAt > 0)
        {
            var candidate = rawKey[..splitAt].Trim();
            if (IsSafeBrainSegment(candidate))
            {
                return new BrainId(candidate);
            }
        }

        return new BrainId("system");
    }

    internal static BrainId InferBrainFromJournalId(JournalId id)
    {
        var raw = id.ToString();
        var slash = raw.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0 && slash + 1 < raw.Length)
        {
            return InferBrainFromGrainKey(raw[(slash + 1)..]);
        }

        return InferBrainFromGrainKey(raw);
    }

    private static bool IsSafeBrainSegment(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 64)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (!(char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    private string ResolveConnectionString(BrainId brain)
    {
        var id = string.IsNullOrWhiteSpace(brain.Value) ? "system" : brain.Value;
        return string.Equals(id, "system", StringComparison.OrdinalIgnoreCase)
            ? _home.SystemSqliteConnectionString
            : _home.BrainSqliteConnectionString(id);
    }

    private SemaphoreSlim GetGate(string connStr)
        => _writeGates.GetOrAdd(connStr, static _ => new SemaphoreSlim(1, 1));

    private void EnsureSchema(string connStr)
    {
        if (_initializedDbs.ContainsKey(connStr))
        {
            return;
        }

        var gate = GetGate(connStr);
        gate.Wait();
        try
        {
            if (_initializedDbs.ContainsKey(connStr))
            {
                return;
            }

            if (_home.IsInMemory)
            {
                _inMemoryHolders.GetOrAdd(connStr, static cs =>
                {
                    var keepAlive = new SqliteConnection(cs);
                    keepAlive.Open();
                    return keepAlive;
                });
            }
            else
            {
                var builder = new SqliteConnectionStringBuilder(connStr);
                var dir = Path.GetDirectoryName(builder.DataSource);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }

            using var conn = new SqliteConnection(connStr);
            conn.Open();
            using var cmd = conn.CreateCommand();
            var syncPragma = _home.Mode == SovereignPersistenceMode.PortableStateful ? "NORMAL" : "NORMAL";
            cmd.CommandText = $"""
                PRAGMA journal_mode = {(_home.IsInMemory ? "MEMORY" : "WAL")};
                PRAGMA synchronous = {syncPragma};
                PRAGMA temp_store = MEMORY;
                PRAGMA busy_timeout = 5000;

                CREATE TABLE IF NOT EXISTS state_records (
                    store_name TEXT NOT NULL,
                    owner_key TEXT NOT NULL,
                    state_name TEXT NOT NULL,
                    payload BLOB NOT NULL,
                    version INTEGER NOT NULL,
                    etag TEXT NOT NULL,
                    state_type TEXT NULL,
                    updated_unix_ms INTEGER NOT NULL,
                    PRIMARY KEY (store_name, owner_key, state_name)
                );

                CREATE TABLE IF NOT EXISTS journal_wal_meta (
                    journal_id TEXT NOT NULL PRIMARY KEY,
                    format_key TEXT NOT NULL,
                    etag TEXT NOT NULL,
                    properties_json TEXT NOT NULL,
                    updated_unix_ms INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS journal_wal_segments (
                    seq INTEGER PRIMARY KEY AUTOINCREMENT,
                    journal_id TEXT NOT NULL,
                    segment_bytes BLOB NOT NULL,
                    created_unix_ms INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_journal_wal_segments_id ON journal_wal_segments(journal_id, seq);

                CREATE TABLE IF NOT EXISTS key_ring (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    scope TEXT NOT NULL,
                    friendly_name TEXT NOT NULL,
                    payload BLOB NOT NULL,
                    is_sealed INTEGER NOT NULL,
                    created_unix_ms INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_key_ring_scope ON key_ring(scope, id);

                CREATE TABLE IF NOT EXISTS orleans_reminders (
                    grain_id TEXT NOT NULL,
                    reminder_name TEXT NOT NULL,
                    grain_hash INTEGER NOT NULL,
                    start_at_ticks INTEGER NOT NULL,
                    period_ticks INTEGER NOT NULL,
                    etag TEXT NOT NULL,
                    PRIMARY KEY (grain_id, reminder_name)
                );
                """;
            cmd.ExecuteNonQuery();
            _initializedDbs[connStr] = true;
        }
        finally
        {
            gate.Release();
        }
    }

    private static async ValueTask<BrainRecordStamp> ReadStampInTxAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string storeName,
        string ownerKey,
        string stateName,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT version, etag
            FROM state_records
            WHERE store_name = $store AND owner_key = $owner AND state_name = $state;
            """;
        cmd.Parameters.AddWithValue("$store", storeName);
        cmd.Parameters.AddWithValue("$owner", ownerKey);
        cmd.Parameters.AddWithValue("$state", stateName);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return new BrainRecordStamp(false, 0, null);
        }

        return new BrainRecordStamp(true, reader.GetInt64(0), reader.GetString(1));
    }

    private static void ValidateOptimisticStamp(
        string ownerKey,
        string stateName,
        BrainRecordStamp current,
        BrainRecordStamp expected)
    {
        if (string.Equals(expected.ETag, "*", StringComparison.Ordinal))
        {
            return;
        }

        if (!expected.Exists && expected.ETag is null)
        {
            if (current.Exists)
            {
                throw new InconsistentStateException(
                    $"State '{ownerKey}/{stateName}' already exists at ETag '{current.ETag}'.",
                    current.ETag ?? string.Empty,
                    string.Empty);
            }

            return;
        }

        if (!current.Exists || !string.Equals(current.ETag, expected.ETag, StringComparison.Ordinal))
        {
            throw new InconsistentStateException(
                $"ETag mismatch for '{ownerKey}/{stateName}': stored='{current.ETag}', expected='{expected.ETag}'.",
                current.ETag ?? string.Empty,
                expected.ETag ?? string.Empty);
        }
    }

    private static string ComposeJournalKey(string grainType, string grainKey)
        => string.IsNullOrWhiteSpace(grainType) ? grainKey : $"{grainType}/{grainKey}";

    private byte[] SealWalIfConfigured(string journalKey, ReadOnlySpan<byte> plaintext)
    {
        if (_custody is null || _home.IsInMemory)
        {
            return plaintext.ToArray();
        }

        var sealedBytes = _custody.Wrap(SealAccount, WalSealContextPrefix + journalKey, plaintext.ToArray());
        var framed = new byte[1 + sealedBytes.Length];
        framed[0] = 0x01; // AEAD-sealed frame marker
        Buffer.BlockCopy(sealedBytes, 0, framed, 1, sealedBytes.Length);
        return framed;
    }

    private byte[] UnsealWalIfConfigured(string journalKey, byte[] stored)
    {
        if (stored.Length > 1 && stored[0] == 0x01 && _custody is not null && !_home.IsInMemory)
        {
            return _custody.Unwrap(SealAccount, WalSealContextPrefix + journalKey, stored[1..]);
        }

        return stored;
    }

    private static string SerializeProps(IReadOnlyDictionary<string, string>? props)
    {
        if (props is null || props.Count == 0)
        {
            return "{}";
        }

        var dict = props is Dictionary<string, string> d ? d : new Dictionary<string, string>(props, StringComparer.Ordinal);
        return JsonSerializer.Serialize(dict, SovereignStorageJsonContext.Default.DictionaryStringString);
    }

    private static IReadOnlyDictionary<string, string> DeserializeProps(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return JsonSerializer.Deserialize(json, SovereignStorageJsonContext.Default.DictionaryStringString)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }
}

/// <summary>Orleans <see cref="IGrainStorage"/> backed by <see cref="SqliteBrainStateStore"/>.</summary>
public sealed class SqliteGrainStorage : IGrainStorage
{
    private readonly string _storeName;
    private readonly SqliteBrainStateStore _store;
    private readonly IGrainStorageSerializer _serializer;

    public SqliteGrainStorage(string storeName, SqliteBrainStateStore store, IGrainStorageSerializer serializer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        _storeName = storeName;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
    }

    public async Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var ownerKey = grainId.ToString();
        var brain = SqliteBrainStateStore.InferBrainFromGrainKey(grainId.Key.ToString() ?? ownerKey);
        var record = await _store.ReadRecordAsync(brain, _storeName, ownerKey, stateName, CancellationToken.None).ConfigureAwait(false);
        if (record is null || record.Bytes.Length == 0)
        {
            grainState.RecordExists = false;
            grainState.ETag = null;
            return;
        }

        grainState.State = _serializer.Deserialize<T>(new BinaryData(record.Bytes));
        grainState.RecordExists = true;
        grainState.ETag = record.Stamp.ETag;
    }

    public async Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var ownerKey = grainId.ToString();
        var brain = SqliteBrainStateStore.InferBrainFromGrainKey(grainId.Key.ToString() ?? ownerKey);
        var binary = _serializer.Serialize(grainState.State);
        var expected = string.IsNullOrEmpty(grainState.ETag)
            ? new BrainRecordStamp(false, 0, null)
            : new BrainRecordStamp(true, 0, grainState.ETag);
        var stamp = await _store.WriteRecordAsync(
            brain,
            _storeName,
            ownerKey,
            stateName,
            binary.ToMemory(),
            typeof(T).FullName,
            expected,
            CancellationToken.None).ConfigureAwait(false);
        grainState.RecordExists = true;
        grainState.ETag = stamp.ETag;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Grain state types and parameterless constructors are preserved by Orleans serializers.")]
    public async Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var ownerKey = grainId.ToString();
        var brain = SqliteBrainStateStore.InferBrainFromGrainKey(grainId.Key.ToString() ?? ownerKey);
        var expected = string.IsNullOrEmpty(grainState.ETag)
            ? new BrainRecordStamp(false, 0, null)
            : new BrainRecordStamp(true, 0, grainState.ETag);
        await _store.ClearRecordAsync(brain, _storeName, ownerKey, stateName, expected, CancellationToken.None).ConfigureAwait(false);
        grainState.State = Activator.CreateInstance<T>();
        grainState.RecordExists = false;
        grainState.ETag = null;
    }
}

/// <summary>
/// Durable <see cref="Orleans.Journaling.IJournalStorageProvider"/> persisting <c>[DurableNeuron]</c> state-machine WAL
/// segments into <see cref="SqliteBrainStateStore"/> (<c>vault.db</c> or <c>:memory:</c>), eliminating <c>VolatileJournalStorage</c> data loss.
/// </summary>
public sealed class SqliteJournalStorageProvider : IJournalStorageProvider
{
    private readonly SqliteBrainStateStore _store;
    private readonly string _formatKey;

    public SqliteJournalStorageProvider(SqliteBrainStateStore store, Microsoft.Extensions.Options.IOptions<JournaledStateManagerOptions>? options = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _formatKey = options?.Value.JournalFormatKey ?? string.Empty;
    }

    public IJournalStorage CreateStorage(JournalId journalId)
        => new SqliteJournalStorage(_store, journalId, _formatKey);

    private sealed class SqliteJournalStorage(
        SqliteBrainStateStore store,
        JournalId journalId,
        string configuredFormatKey) : IJournalStorage
    {
        private readonly BrainId _brain = SqliteBrainStateStore.InferBrainFromJournalId(journalId);
        private readonly string _rawKey = journalId.ToString();

        public bool IsCompactionRequested => false;

        public ValueTask<bool> CreateIfNotExistsAsync(
            IReadOnlyDictionary<string, string>? metadata,
            CancellationToken cancellationToken = default)
            => store.CreateJournalMetadataIfNotExistsAsync(journalId, configuredFormatKey, metadata, cancellationToken);

        public ValueTask<IJournalMetadata?> GetMetadataAsync(CancellationToken cancellationToken = default)
            => store.GetJournalMetadataAsync(journalId, cancellationToken);

        public ValueTask<IJournalMetadata?> UpdateMetadataAsync(
            IReadOnlyDictionary<string, string>? set = null,
            IEnumerable<string>? remove = null,
            string? expectedETag = null,
            CancellationToken cancellationToken = default)
            => store.UpdateJournalMetadataAsync(journalId, set, remove, expectedETag, cancellationToken);

        public async ValueTask ReadAsync(IJournalStorageConsumer consumer, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(consumer);
            var metadata = await store.GetJournalMetadataAsync(journalId, cancellationToken).ConfigureAwait(false);
            if (metadata is null)
            {
                consumer.Complete(JournalMetadata.Empty);
                return;
            }

            var segments = new List<ReadOnlyMemory<byte>>();
            await foreach (var segment in store.ReadWalSegmentsAsync(_brain, string.Empty, _rawKey, cancellationToken).ConfigureAwait(false))
            {
                segments.Add(segment);
            }

            if (segments.Count == 0)
            {
                consumer.Complete(metadata);
                return;
            }

            consumer.Read(segments, metadata, complete: true);
        }

        public ValueTask AppendAsync(ReadOnlySequence<byte> value, CancellationToken cancellationToken = default)
        {
            if (value.IsEmpty)
            {
                return ValueTask.CompletedTask;
            }

            var bytes = value.IsSingleSegment ? value.First : value.ToArray();
            return store.AppendWalSegmentAsync(_brain, string.Empty, _rawKey, bytes, cancellationToken);
        }

        public ValueTask ReplaceAsync(ReadOnlySequence<byte> value, CancellationToken cancellationToken = default)
        {
            var bytes = value.IsEmpty
                ? ReadOnlyMemory<byte>.Empty
                : (value.IsSingleSegment ? value.First : value.ToArray());
            return store.ReplaceWalSnapshotAsync(_brain, string.Empty, _rawKey, bytes, cancellationToken);
        }

        public ValueTask DeleteAsync(CancellationToken cancellationToken = default)
            => store.DeleteJournalAsync(journalId, cancellationToken);
    }
}

/// <summary>Orleans <see cref="IReminderTable"/> backed by <see cref="SqliteBrainStateStore"/>.</summary>
public sealed class SqliteReminderTable(SqliteBrainStateStore store) : IReminderTable
{
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        _ = store.SystemConnectionString;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public async Task<ReminderTableData> ReadRows(GrainId grainId)
    {
        await using var conn = new SqliteConnection(store.SystemConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT grain_id, reminder_name, start_at_ticks, period_ticks, etag
            FROM orleans_reminders
            WHERE grain_id = $gid;
            """;
        cmd.Parameters.AddWithValue("$gid", grainId.ToString());
        return new ReminderTableData(await ReadEntriesAsync(cmd).ConfigureAwait(false));
    }

    public async Task<ReminderTableData> ReadRows(uint begin, uint end)
    {
        await using var conn = new SqliteConnection(store.SystemConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT grain_id, reminder_name, start_at_ticks, period_ticks, etag, grain_hash FROM orleans_reminders;";
        var all = new List<ReminderEntry>();
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            var hash = unchecked((uint)reader.GetInt64(5));
            if (InRange(hash, begin, end))
            {
                all.Add(ToReminderEntry(reader));
            }
        }

        return new ReminderTableData(all);
    }

    public async Task<ReminderEntry?> ReadRow(GrainId grainId, string reminderName)
    {
        await using var conn = new SqliteConnection(store.SystemConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT grain_id, reminder_name, start_at_ticks, period_ticks, etag
            FROM orleans_reminders
            WHERE grain_id = $gid AND reminder_name = $name;
            """;
        cmd.Parameters.AddWithValue("$gid", grainId.ToString());
        cmd.Parameters.AddWithValue("$name", reminderName);
        var list = await ReadEntriesAsync(cmd).ConfigureAwait(false);
        return list.Count > 0 ? list[0] : null;
    }

    public async Task<string?> UpsertRow(ReminderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var connStr = store.SystemConnectionString;
        var gate = store.SystemWriteGate;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var nextEtag = Guid.NewGuid().ToString("N");
            long hash = entry.GrainId.GetUniformHashCode();
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO orleans_reminders (grain_id, reminder_name, grain_hash, start_at_ticks, period_ticks, etag)
                VALUES ($gid, $name, $hash, $start, $period, $etag)
                ON CONFLICT(grain_id, reminder_name) DO UPDATE SET
                    grain_hash = excluded.grain_hash,
                    start_at_ticks = excluded.start_at_ticks,
                    period_ticks = excluded.period_ticks,
                    etag = excluded.etag;
                """;
            cmd.Parameters.AddWithValue("$gid", entry.GrainId.ToString());
            cmd.Parameters.AddWithValue("$name", entry.ReminderName);
            cmd.Parameters.AddWithValue("$hash", hash);
            cmd.Parameters.AddWithValue("$start", entry.StartAt.ToUniversalTime().Ticks);
            cmd.Parameters.AddWithValue("$period", entry.Period.Ticks);
            cmd.Parameters.AddWithValue("$etag", nextEtag);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            return nextEtag;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> RemoveRow(GrainId grainId, string reminderName, string eTag)
    {
        var connStr = store.SystemConnectionString;
        var gate = store.SystemWriteGate;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                DELETE FROM orleans_reminders
                WHERE grain_id = $gid AND reminder_name = $name AND etag = $etag;
                """;
            cmd.Parameters.AddWithValue("$gid", grainId.ToString());
            cmd.Parameters.AddWithValue("$name", reminderName);
            cmd.Parameters.AddWithValue("$etag", eTag ?? string.Empty);
            var deleted = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            return deleted > 0;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task TestOnlyClearTable()
    {
        var connStr = store.SystemConnectionString;
        var gate = store.SystemWriteGate;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(connStr);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM orleans_reminders;";
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task<List<ReminderEntry>> ReadEntriesAsync(SqliteCommand cmd)
    {
        var rows = new List<ReminderEntry>();
        await using var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            rows.Add(ToReminderEntry(reader));
        }

        return rows;
    }

    private static ReminderEntry ToReminderEntry(SqliteDataReader reader)
        => new()
        {
            GrainId = GrainId.Parse(reader.GetString(0)),
            ReminderName = reader.GetString(1),
            StartAt = new DateTime(reader.GetInt64(2), DateTimeKind.Utc),
            Period = TimeSpan.FromTicks(reader.GetInt64(3)),
            ETag = reader.GetString(4),
        };

    private static bool InRange(uint hash, uint begin, uint end)
        => begin < end ? (hash > begin && hash <= end) : (hash > begin || hash <= end);
}

/// <summary>
/// DataProtection <see cref="IXmlRepository"/> backed by <see cref="IBrainStateStore"/> so cookie & ticket keys
/// stay sealed inside <c>&lt;Home&gt;/system.vault.db</c> (or RAM in Amnesic mode) and NEVER leak to <c>%LOCALAPPDATA%\ASP.NET\DataProtection-Keys</c>.
/// </summary>
public sealed class BrainStateDataProtectionRepository(IBrainStateStore stateStore, string scope = "dataprotection") : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        var rows = Task.Run(async () => await stateStore.ReadKeyRingAsync(scope, CancellationToken.None).ConfigureAwait(false))
            .GetAwaiter().GetResult();
        var elements = new List<XElement>(rows.Count);
        foreach (var (_, payload) in rows)
        {
            elements.Add(XElement.Parse(Encoding.UTF8.GetString(payload)));
        }

        return elements;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        var xmlBytes = Encoding.UTF8.GetBytes(element.ToString(SaveOptions.DisableFormatting));
        Task.Run(async () => await stateStore.WriteKeyRingEntryAsync(scope, friendlyName ?? string.Empty, xmlBytes, CancellationToken.None).ConfigureAwait(false))
            .GetAwaiter().GetResult();
    }
}
