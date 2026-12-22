using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.State;
using Npgsql;

namespace IntoChat.Modules.Infrastructure.Storage;

public sealed record BrainJournalMetadataRecord(
    string FormatKey,
    string ETag,
    IReadOnlyDictionary<string, string> Properties);

public interface IBrainJournalMetadataStore
{
    ValueTask<bool> CreateJournalMetadataIfNotExistsAsync(
        string rawKey,
        string formatKey,
        IReadOnlyDictionary<string, string>? metadata,
        CancellationToken ct = default);

    ValueTask<BrainJournalMetadataRecord?> GetJournalMetadataAsync(string rawKey, CancellationToken ct = default);

    ValueTask<BrainJournalMetadataRecord?> UpdateJournalMetadataAsync(
        string rawKey,
        IReadOnlyDictionary<string, string>? set = null,
        IEnumerable<string>? remove = null,
        string? expectedETag = null,
        CancellationToken ct = default);

    ValueTask DeleteJournalAsync(string rawKey, CancellationToken ct = default);
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class BrainJournalJsonContext : JsonSerializerContext;

public sealed partial class PostgresBrainStateStore : IBrainJournalMetadataStore
{
    private const string JournalMetaTableSql = """
        CREATE TABLE IF NOT EXISTS journal_wal_meta (
            journal_key TEXT PRIMARY KEY,
            format_key TEXT NOT NULL,
            etag TEXT NOT NULL,
            properties_json TEXT NOT NULL,
            updated_unix_ms BIGINT NOT NULL
        );
        """;

    private int _journalSchemaReady;

    public static BrainId InferBrainFromGrainKey(string grainKey)
    {
        if (string.IsNullOrWhiteSpace(grainKey)) { return new BrainId("system"); }
        var slash = grainKey.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 ? new BrainId(grainKey[..slash]) : new BrainId("system");
    }

    public static BrainId InferBrainFromJournalKey(string journalKey) => InferBrainFromGrainKey(journalKey);

    public async ValueTask<bool> CreateJournalMetadataIfNotExistsAsync(
        string rawKey, string formatKey, IReadOnlyDictionary<string, string>? metadata, CancellationToken ct = default)
    {
        await EnsureJournalSchemaAsync(ct).ConfigureAwait(false);
        var props = metadata is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(metadata, StringComparer.Ordinal);
        var json = JsonSerializer.Serialize(props, BrainJournalJsonContext.Default.DictionaryStringString);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO journal_wal_meta (journal_key, format_key, etag, properties_json, updated_unix_ms) VALUES (@k, @f, @e, @p, @u) ON CONFLICT (journal_key) DO NOTHING;",
            conn);
        _ = cmd.Parameters.AddWithValue("k", rawKey);
        _ = cmd.Parameters.AddWithValue("f", formatKey ?? string.Empty);
        _ = cmd.Parameters.AddWithValue("e", Guid.NewGuid().ToString("N"));
        _ = cmd.Parameters.AddWithValue("p", json);
        _ = cmd.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
    }

    public async ValueTask<BrainJournalMetadataRecord?> GetJournalMetadataAsync(string rawKey, CancellationToken ct = default)
    {
        await EnsureJournalSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("SELECT format_key, etag, properties_json FROM journal_wal_meta WHERE journal_key = @k;", conn);
        _ = cmd.Parameters.AddWithValue("k", rawKey);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) { return null; }
        var props = JsonSerializer.Deserialize(reader.GetString(2), BrainJournalJsonContext.Default.DictionaryStringString)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        return new BrainJournalMetadataRecord(reader.GetString(0), reader.GetString(1), props);
    }

    public async ValueTask<BrainJournalMetadataRecord?> UpdateJournalMetadataAsync(
        string rawKey, IReadOnlyDictionary<string, string>? set = null, IEnumerable<string>? remove = null, string? expectedETag = null, CancellationToken ct = default)
    {
        var current = await GetJournalMetadataAsync(rawKey, ct).ConfigureAwait(false);
        if (current is null) { return null; }
        if (!string.IsNullOrEmpty(expectedETag) && !string.Equals(current.ETag, expectedETag, StringComparison.Ordinal)) { return null; }
        var nextProps = new Dictionary<string, string>(current.Properties, StringComparer.Ordinal);
        if (remove is not null) { foreach (var k in remove) { _ = nextProps.Remove(k); } }
        if (set is not null) { foreach (var (k, v) in set) { nextProps[k] = v; } }
        var nextEtag = Guid.NewGuid().ToString("N");
        var json = JsonSerializer.Serialize(nextProps, BrainJournalJsonContext.Default.DictionaryStringString);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "UPDATE journal_wal_meta SET etag = @e, properties_json = @p, updated_unix_ms = @u WHERE journal_key = @k;", conn);
        _ = cmd.Parameters.AddWithValue("e", nextEtag);
        _ = cmd.Parameters.AddWithValue("p", json);
        _ = cmd.Parameters.AddWithValue("u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _ = cmd.Parameters.AddWithValue("k", rawKey);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return new BrainJournalMetadataRecord(current.FormatKey, nextEtag, nextProps);
    }

    public async ValueTask DeleteJournalAsync(string rawKey, CancellationToken ct = default)
    {
        await EnsureJournalSchemaAsync(ct).ConfigureAwait(false);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (var delMeta = new NpgsqlCommand("DELETE FROM journal_wal_meta WHERE journal_key = @k;", conn, tx))
        {
            _ = delMeta.Parameters.AddWithValue("k", rawKey);
            _ = await delMeta.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        await using (var delWal = new NpgsqlCommand("DELETE FROM brain_wal_segments WHERE journal_key = @k;", conn, tx))
        {
            _ = delWal.Parameters.AddWithValue("k", $"/{rawKey}");
            _ = await delWal.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private async ValueTask EnsureJournalSchemaAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _journalSchemaReady) == 1) { return; }
        await _schemaGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _journalSchemaReady) == 1) { return; }
            await using var conn = await _dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(JournalMetaTableSql, conn);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _journalSchemaReady, 1);
        }
        finally
        {
            _ = _schemaGate.Release();
        }
    }
}
