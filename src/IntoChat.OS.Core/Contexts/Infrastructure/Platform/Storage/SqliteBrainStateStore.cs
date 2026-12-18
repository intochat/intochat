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

        return await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            connStr,
            """
            SELECT payload, version, etag, state_type
            FROM state_records
            WHERE store_name = $store AND owner_key = $owner AND state_name = $state;
            """,
            static reader =>
            {
                var rawPayload = (byte[])reader.GetValue(0);
                var version = reader.GetInt64(1);
                var etag = reader.GetString(2);
                var stateType = reader.IsDBNull(3) ? null : reader.GetString(3);
                return new StoredStateRecord(rawPayload, version, stateType, new BrainRecordStamp(true, version, etag));
            },
            ct,
            ("$store", storeName),
            ("$owner", ownerKey),
            ("$state", stateName)).ConfigureAwait(false);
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
        return await SqliteConnectionHelper.WithTransactionAsync(connStr, GetGate(connStr), async (conn, tx) =>
        {
            var current = await ReadStampInTxAsync(conn, tx, storeName, ownerKey, stateName, ct).ConfigureAwait(false);
            ValidateOptimisticStamp(ownerKey, stateName, current, expected);

            var nextVersion = current.Exists ? current.Version + 1 : 1;
            var nextEtag = nextVersion.ToString(CultureInfo.InvariantCulture);

            await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn,
                tx,
                """
                INSERT INTO state_records (store_name, owner_key, state_name, payload, version, etag, state_type, updated_unix_ms)
                VALUES ($store, $owner, $state, $payload, $version, $etag, $type, $now)
                ON CONFLICT(store_name, owner_key, state_name) DO UPDATE SET
                    payload = excluded.payload,
                    version = excluded.version,
                    etag = excluded.etag,
                    state_type = excluded.state_type,
                    updated_unix_ms = excluded.updated_unix_ms;
                """,
                ct,
                ("$store", storeName),
                ("$owner", ownerKey),
                ("$state", stateName),
                ("$payload", payload.ToArray()),
                ("$version", nextVersion),
                ("$etag", nextEtag),
                ("$type", stateType),
                ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);

            return new BrainRecordStamp(true, nextVersion, nextEtag);
        }, ct).ConfigureAwait(false);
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
        return await SqliteConnectionHelper.WithTransactionAsync(connStr, GetGate(connStr), async (conn, tx) =>
        {
            var current = await ReadStampInTxAsync(conn, tx, storeName, ownerKey, stateName, ct).ConfigureAwait(false);
            if (expected.Exists || expected.ETag is not null)
            {
                ValidateOptimisticStamp(ownerKey, stateName, current, expected);
            }

            await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn,
                tx,
                """
                DELETE FROM state_records
                WHERE store_name = $store AND owner_key = $owner AND state_name = $state;
                """,
                ct,
                ("$store", storeName),
                ("$owner", ownerKey),
                ("$state", stateName)).ConfigureAwait(false);

            return new BrainRecordStamp(false, 0, null);
        }, ct).ConfigureAwait(false);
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
        await SqliteConnectionHelper.WithGateAsync(GetGate(connStr), async () =>
        {
            var stored = SealWalIfConfigured(journalKey, segmentBytes.Span);
            await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                """
                INSERT INTO journal_wal_segments (journal_id, segment_bytes, created_unix_ms)
                VALUES ($id, $bytes, $now);
                """,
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
        await SqliteConnectionHelper.WithTransactionAsync(connStr, GetGate(connStr), async (conn, tx) =>
        {
            await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn,
                tx,
                "DELETE FROM journal_wal_segments WHERE journal_id = $id;",
                ct,
                ("$id", journalKey)).ConfigureAwait(false);

            if (!compactedSnapshot.IsEmpty)
            {
                var stored = SealWalIfConfigured(journalKey, compactedSnapshot.Span);
                await SqliteConnectionHelper.ExecuteNonQueryAsync(
                    conn,
                    tx,
                    """
                    INSERT INTO journal_wal_segments (journal_id, segment_bytes, created_unix_ms)
                    VALUES ($id, $bytes, $now);
                    """,
                    ct,
                    ("$id", journalKey),
                    ("$bytes", stored),
                    ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
            }
        }, ct).ConfigureAwait(false);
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
        await SqliteConnectionHelper.WithGateAsync(GetGate(connStr), async () =>
        {
            var raw = payload.ToArray();
            var isSealed = false;
            if (_custody is not null)
            {
                raw = _custody.Wrap(SealAccount, KeyRingSealContextPrefix + scope, raw);
                isSealed = true;
            }

            await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                """
                INSERT INTO key_ring (scope, friendly_name, payload, is_sealed, created_unix_ms)
                VALUES ($scope, $name, $payload, $sealed, $now);
                """,
                ct,
                ("$scope", scope),
                ("$name", friendlyName ?? string.Empty),
                ("$payload", raw),
                ("$sealed", isSealed ? 1 : 0),
                ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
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
        return await SqliteConnectionHelper.WithGateAsync(GetGate(connStr), async () =>
        {
            var inserted = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                """
                INSERT OR IGNORE INTO journal_wal_meta (journal_id, format_key, etag, properties_json, updated_unix_ms)
                VALUES ($id, $fmt, '1', $props, $now);
                """,
                ct,
                ("$id", journalId.ToString()),
                ("$fmt", formatKey ?? string.Empty),
                ("$props", SerializeProps(properties)),
                ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
            return inserted > 0;
        }, ct).ConfigureAwait(false);
    }

    internal async ValueTask<IJournalMetadata?> GetJournalMetadataAsync(JournalId journalId, CancellationToken ct)
    {
        var brain = InferBrainFromJournalId(journalId);
        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);

        return await SqliteConnectionHelper.QuerySingleOrDefaultAsync<IJournalMetadata>(
            connStr,
            "SELECT format_key, etag, properties_json FROM journal_wal_meta WHERE journal_id = $id;",
            static reader => new JournalMetadata(reader.GetString(0), reader.GetString(1), DeserializeProps(reader.GetString(2))),
            ct,
            ("$id", journalId.ToString())).ConfigureAwait(false);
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
        return await SqliteConnectionHelper.WithTransactionAsync<IJournalMetadata?>(connStr, GetGate(connStr), async (conn, tx) =>
        {
            var existing = await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
                conn,
                tx,
                "SELECT format_key, etag, properties_json FROM journal_wal_meta WHERE journal_id = $id;",
                static reader => (
                    Format: reader.GetString(0),
                    ETag: reader.GetString(1),
                    Props: new Dictionary<string, string>(DeserializeProps(reader.GetString(2)), StringComparer.Ordinal)),
                ct,
                ("$id", journalId.ToString())).ConfigureAwait(false);

            if (existing == default)
            {
                return null;
            }

            if (expectedETag is not null && !string.Equals(existing.ETag, expectedETag, StringComparison.Ordinal))
            {
                return null;
            }

            if (remove is not null)
            {
                foreach (var k in remove)
                {
                    existing.Props.Remove(k);
                }
            }

            if (set is not null)
            {
                foreach (var (k, v) in set)
                {
                    existing.Props[k] = v;
                }
            }

            var nextEtagNum = long.TryParse(existing.ETag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n + 1 : 2;
            var nextEtag = nextEtagNum.ToString(CultureInfo.InvariantCulture);

            await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn,
                tx,
                """
                UPDATE journal_wal_meta
                SET etag = $etag, properties_json = $props, updated_unix_ms = $now
                WHERE journal_id = $id;
                """,
                ct,
                ("$etag", nextEtag),
                ("$props", SerializeProps(existing.Props)),
                ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
                ("$id", journalId.ToString())).ConfigureAwait(false);

            return new JournalMetadata(existing.Format, nextEtag, existing.Props);
        }, ct).ConfigureAwait(false);
    }

    internal async ValueTask DeleteJournalAsync(JournalId journalId, CancellationToken ct)
    {
        var brain = InferBrainFromJournalId(journalId);
        var connStr = ResolveConnectionString(brain);
        EnsureSchema(connStr);
        await SqliteConnectionHelper.WithTransactionAsync(connStr, GetGate(connStr), async (conn, tx) =>
        {
            var id = journalId.ToString();
            await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx, "DELETE FROM journal_wal_segments WHERE journal_id = $id;", ct, ("$id", id)).ConfigureAwait(false);
            await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx, "DELETE FROM journal_wal_meta WHERE journal_id = $id;", ct, ("$id", id)).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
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
        => await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            conn,
            tx,
            """
            SELECT version, etag
            FROM state_records
            WHERE store_name = $store AND owner_key = $owner AND state_name = $state;
            """,
            static reader => new BrainRecordStamp(true, reader.GetInt64(0), reader.GetString(1)),
            ct,
            ("$store", storeName),
            ("$owner", ownerKey),
            ("$state", stateName)).ConfigureAwait(false);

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
        => new(await SqliteConnectionHelper.QueryListAsync(
            store.SystemConnectionString,
            """
            SELECT grain_id, reminder_name, start_at_ticks, period_ticks, etag
            FROM orleans_reminders
            WHERE grain_id = $gid;
            """,
            ToReminderEntry,
            CancellationToken.None,
            ("$gid", grainId.ToString())).ConfigureAwait(false));

    public async Task<ReminderTableData> ReadRows(uint begin, uint end)
    {
        var all = await SqliteConnectionHelper.QueryListAsync(
            store.SystemConnectionString,
            "SELECT grain_id, reminder_name, start_at_ticks, period_ticks, etag, grain_hash FROM orleans_reminders;",
            static reader => (Entry: ToReminderEntry(reader), Hash: unchecked((uint)reader.GetInt64(5))),
            CancellationToken.None).ConfigureAwait(false);
        return new ReminderTableData([.. all.Where(x => InRange(x.Hash, begin, end)).Select(static x => x.Entry)]);
    }

    public async Task<ReminderEntry?> ReadRow(GrainId grainId, string reminderName)
        => await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            store.SystemConnectionString,
            """
            SELECT grain_id, reminder_name, start_at_ticks, period_ticks, etag
            FROM orleans_reminders
            WHERE grain_id = $gid AND reminder_name = $name;
            """,
            ToReminderEntry,
            CancellationToken.None,
            ("$gid", grainId.ToString()),
            ("$name", reminderName)).ConfigureAwait(false);

    public async Task<string?> UpsertRow(ReminderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var connStr = store.SystemConnectionString;
        return await SqliteConnectionHelper.WithGateAsync(store.SystemWriteGate, async () =>
        {
            var nextEtag = Guid.NewGuid().ToString("N");
            long hash = entry.GrainId.GetUniformHashCode();
            await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                """
                INSERT INTO orleans_reminders (grain_id, reminder_name, grain_hash, start_at_ticks, period_ticks, etag)
                VALUES ($gid, $name, $hash, $start, $period, $etag)
                ON CONFLICT(grain_id, reminder_name) DO UPDATE SET
                    grain_hash = excluded.grain_hash,
                    start_at_ticks = excluded.start_at_ticks,
                    period_ticks = excluded.period_ticks,
                    etag = excluded.etag;
                """,
                CancellationToken.None,
                ("$gid", entry.GrainId.ToString()),
                ("$name", entry.ReminderName),
                ("$hash", hash),
                ("$start", entry.StartAt.ToUniversalTime().Ticks),
                ("$period", entry.Period.Ticks),
                ("$etag", nextEtag)).ConfigureAwait(false);
            return (string?)nextEtag;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task<bool> RemoveRow(GrainId grainId, string reminderName, string eTag)
    {
        var connStr = store.SystemConnectionString;
        return await SqliteConnectionHelper.WithGateAsync(store.SystemWriteGate, async () =>
        {
            var deleted = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                """
                DELETE FROM orleans_reminders
                WHERE grain_id = $gid AND reminder_name = $name AND etag = $etag;
                """,
                CancellationToken.None,
                ("$gid", grainId.ToString()),
                ("$name", reminderName),
                ("$etag", eTag ?? string.Empty)).ConfigureAwait(false);
            return deleted > 0;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task TestOnlyClearTable()
    {
        var connStr = store.SystemConnectionString;
        await SqliteConnectionHelper.WithGateAsync(
            store.SystemWriteGate,
            async () => _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(connStr, "DELETE FROM orleans_reminders;", CancellationToken.None).ConfigureAwait(false),
            CancellationToken.None).ConfigureAwait(false);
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
