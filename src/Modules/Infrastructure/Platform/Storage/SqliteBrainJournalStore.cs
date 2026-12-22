using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.State;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Host.Storage;

public sealed partial class SqliteBrainStateStore
{
    internal async ValueTask<bool> CreateJournalMetadataIfNotExistsAsync(
        string journalKey, string formatKey, IReadOnlyDictionary<string, string>? properties, CancellationToken ct)
    {
        var connStr = PrepareBrainDatabase(SqlStateStoreHelpers.InferBrainFromJournalKey(journalKey));
        return await SqliteConnectionHelper.WithGateAsync(GetGate(connStr), async () =>
        {
            var inserted = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                "INSERT OR IGNORE INTO journal_wal_meta (journal_id, format_key, etag, properties_json, updated_unix_ms) VALUES ($id, $fmt, '1', $props, $now);",
                ct, ("$id", journalKey), ("$fmt", formatKey ?? string.Empty), ("$props", SerializeProps(properties)), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
            return inserted > 0;
        }, ct).ConfigureAwait(false);
    }

    internal ValueTask<BrainJournalMetadata?> GetJournalMetadataAsync(string journalKey, CancellationToken ct)
    {
        var connStr = PrepareBrainDatabase(SqlStateStoreHelpers.InferBrainFromJournalKey(journalKey));
        return SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            connStr,
            "SELECT format_key, etag, properties_json FROM journal_wal_meta WHERE journal_id = $id;",
            static reader => new BrainJournalMetadata(reader.GetString(0), reader.GetString(1), DeserializeProps(reader.GetString(2))),
            ct, ("$id", journalKey));
    }

    internal ValueTask<BrainJournalMetadata?> UpdateJournalMetadataAsync(
        string journalKey, IReadOnlyDictionary<string, string>? set, IEnumerable<string>? remove, string? expectedETag, CancellationToken ct)
    {
        var connStr = PrepareBrainDatabase(SqlStateStoreHelpers.InferBrainFromJournalKey(journalKey));
        return SqliteConnectionHelper.WithTransactionAsync<BrainJournalMetadata?>(connStr, GetGate(connStr), async (conn, tx) =>
        {
            var existing = await ReadJournalMetaRowAsync(conn, tx, journalKey, ct).ConfigureAwait(false);
            if (existing == default || (expectedETag is not null && !string.Equals(existing.ETag, expectedETag, StringComparison.Ordinal))) { return null; }
            MergeJournalProps(existing.Props, set, remove);
            var nextEtag = (long.TryParse(existing.ETag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n + 1 : 2).ToString(CultureInfo.InvariantCulture);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn, tx, "UPDATE journal_wal_meta SET etag = $etag, properties_json = $props, updated_unix_ms = $now WHERE journal_id = $id;",
                ct, ("$etag", nextEtag), ("$props", SerializeProps(existing.Props)), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ("$id", journalKey)).ConfigureAwait(false);
            return new BrainJournalMetadata(existing.Format, nextEtag, existing.Props);
        }, ct);
    }

    internal ValueTask DeleteJournalAsync(string journalKey, CancellationToken ct)
    {
        var connStr = PrepareBrainDatabase(SqlStateStoreHelpers.InferBrainFromJournalKey(journalKey));
        return SqliteConnectionHelper.WithTransactionAsync(connStr, GetGate(connStr), async (conn, tx) =>
        {
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx, "DELETE FROM journal_wal_segments WHERE journal_id = $id;", ct, ("$id", journalKey)).ConfigureAwait(false);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx, "DELETE FROM journal_wal_meta WHERE journal_id = $id;", ct, ("$id", journalKey)).ConfigureAwait(false);
        }, ct);
    }

    private string PrepareBrainDatabase(BrainId brain)
    {
        var id = SqlStateStoreHelpers.NormalizeBrainId(brain);
        var connStr = string.Equals(id, "system", StringComparison.OrdinalIgnoreCase) ? _home.SystemSqliteConnectionString : _home.BrainSqliteConnectionString(id);
        EnsureSchema(connStr);
        return connStr;
    }

    private SemaphoreSlim GetGate(string connStr) => _writeGates.GetOrAdd(connStr, static _ => new SemaphoreSlim(1, 1));

    private void EnsureSchema(string connStr)
    {
        if (_initializedDbs.ContainsKey(connStr)) { return; }
        var gate = GetGate(connStr);
        gate.Wait();
        try { if (!_initializedDbs.ContainsKey(connStr)) { InitializeSqliteDatabase(connStr); _initializedDbs[connStr] = true; } }
        finally { _ = gate.Release(); }
    }

    private void InitializeSqliteDatabase(string connStr)
    {
        if (_home.IsInMemory) { _ = _inMemoryHolders.GetOrAdd(connStr, static cs => { var ka = new SqliteConnection(cs); ka.Open(); return ka; }); }
        else if (Path.GetDirectoryName(new SqliteConnectionStringBuilder(connStr).DataSource) is { Length: > 0 } dir) { _ = System.IO.Directory.CreateDirectory(dir); }
        using var conn = new SqliteConnection(connStr);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            PRAGMA journal_mode = {(_home.IsInMemory ? "MEMORY" : "WAL")};
            PRAGMA synchronous = NORMAL;
            PRAGMA temp_store = MEMORY;
            PRAGMA busy_timeout = 5000;
            CREATE TABLE IF NOT EXISTS state_records (store_name TEXT NOT NULL, owner_key TEXT NOT NULL, state_name TEXT NOT NULL, payload BLOB NOT NULL, version INTEGER NOT NULL, etag TEXT NOT NULL, state_type TEXT NULL, updated_unix_ms INTEGER NOT NULL, PRIMARY KEY (store_name, owner_key, state_name));
            CREATE TABLE IF NOT EXISTS journal_wal_meta (journal_id TEXT NOT NULL PRIMARY KEY, format_key TEXT NOT NULL, etag TEXT NOT NULL, properties_json TEXT NOT NULL, updated_unix_ms INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS journal_wal_segments (seq INTEGER PRIMARY KEY AUTOINCREMENT, journal_id TEXT NOT NULL, segment_bytes BLOB NOT NULL, created_unix_ms INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_journal_wal_segments_id ON journal_wal_segments(journal_id, seq);
            CREATE TABLE IF NOT EXISTS key_ring (id INTEGER PRIMARY KEY AUTOINCREMENT, scope TEXT NOT NULL, friendly_name TEXT NOT NULL, payload BLOB NOT NULL, is_sealed INTEGER NOT NULL, created_unix_ms INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_key_ring_scope ON key_ring(scope, id);
            CREATE TABLE IF NOT EXISTS orleans_reminders (grain_id TEXT NOT NULL, reminder_name TEXT NOT NULL, grain_hash INTEGER NOT NULL, start_at_ticks INTEGER NOT NULL, period_ticks INTEGER NOT NULL, etag TEXT NOT NULL, PRIMARY KEY (grain_id, reminder_name));
            """;
        _ = cmd.ExecuteNonQuery();
    }

    private static ValueTask<BrainRecordStamp> ReadStampInTxAsync(SqliteConnection conn, SqliteTransaction tx, string storeName, string ownerKey, string stateName, CancellationToken ct)
        => SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            conn, tx, "SELECT version, etag FROM state_records WHERE store_name = $store AND owner_key = $owner AND state_name = $state;",
            static reader => new BrainRecordStamp(true, reader.GetInt64(0), reader.GetString(1)),
            ct, ("$store", storeName), ("$owner", ownerKey), ("$state", stateName));

    private static ValueTask<(string Format, string ETag, Dictionary<string, string> Props)> ReadJournalMetaRowAsync(SqliteConnection conn, SqliteTransaction tx, string journalKey, CancellationToken ct)
        => SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            conn, tx, "SELECT format_key, etag, properties_json FROM journal_wal_meta WHERE journal_id = $id;",
            static reader => (reader.GetString(0), reader.GetString(1), new Dictionary<string, string>(DeserializeProps(reader.GetString(2)), StringComparer.Ordinal)),
            ct, ("$id", journalKey));

    private static void MergeJournalProps(Dictionary<string, string> props, IReadOnlyDictionary<string, string>? set, IEnumerable<string>? remove)
    {
        if (remove is not null) { foreach (var k in remove) { _ = props.Remove(k); } }
        if (set is not null) { foreach (var (k, v) in set) { props[k] = v; } }
    }

    private byte[] SealWalIfConfigured(string journalKey, ReadOnlySpan<byte> plaintext)
        => _custody is null || _home.IsInMemory
            ? plaintext.ToArray()
            : CustodySealedFileStore.WrapPayload(_custody, SealAccount, WalSealContextPrefix + journalKey, plaintext);

    private byte[] UnsealWalIfConfigured(string journalKey, byte[] stored)
        => stored.Length > 1 && stored[0] == CustodySealedFileStore.SealedMarker && _custody is not null && !_home.IsInMemory
            ? _custody.Unwrap(SealAccount, WalSealContextPrefix + journalKey, stored[1..])
            : stored;

    private static string SerializeProps(IReadOnlyDictionary<string, string>? props)
    {
        if (props is null || props.Count == 0) { return "{}"; }
        var dict = props is Dictionary<string, string> d ? d : new Dictionary<string, string>(props, StringComparer.Ordinal);
        return JsonSerializer.Serialize(dict, SovereignStorageJsonContext.Default.DictionaryStringString);
    }

    private static IReadOnlyDictionary<string, string> DeserializeProps(string json)
        => string.IsNullOrWhiteSpace(json)
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : JsonSerializer.Deserialize(json, SovereignStorageJsonContext.Default.DictionaryStringString) ?? new Dictionary<string, string>(StringComparer.Ordinal);
}
