using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace IntoChat.Memory;

internal sealed class HybridMemoryPersistence
{
    private const string DbFileName = "memory.db";
    private const string LegacyJsonFileName = "memory-items.json";

    private readonly string? _directory;
    private readonly string? _dbPath;
    private readonly string? _legacyJsonPath;
    private readonly string? _connectionString;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _initialized;

    public HybridMemoryPersistence(string? storageDirectory)
    {
        if (string.IsNullOrWhiteSpace(storageDirectory))
        {
            return;
        }

        _directory = storageDirectory.Trim();
        _dbPath = Path.Combine(_directory, DbFileName);
        _legacyJsonPath = Path.Combine(_directory, LegacyJsonFileName);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
    }

    public bool IsEnabled => _connectionString is not null;

    public MemoryItem[] LoadAll()
    {
        if (!IsEnabled || (!File.Exists(_dbPath) && !File.Exists(_legacyJsonPath)))
        {
            return [];
        }

        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM memory_items";
        using var reader = cmd.ExecuteReader();
        var results = new List<MemoryItem>();
        while (reader.Read())
        {
            var item = JsonSerializer.Deserialize(reader.GetString(0), MemoryContractsJsonContext.Default.MemoryItem);
            if (item is not null)
            {
                results.Add(item);
            }
        }

        return [.. results];
    }

    public async Task UpsertItemAsync(MemoryItem item, CancellationToken ct)
    {
        if (!IsEnabled)
        {
            return;
        }

        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(item, MemoryContractsJsonContext.Default.MemoryItem);

        await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await ExecuteUpsertAsync(conn, tx, item, json, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteItemAsync(string brainId, string memoryId, CancellationToken ct)
    {
        if (!IsEnabled)
        {
            return;
        }

        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM memory_items WHERE brain_id = $b AND memory_id = $id";
            cmd.Parameters.AddWithValue("$b", brainId);
            cmd.Parameters.AddWithValue("$id", memoryId);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using (var fts = conn.CreateCommand())
        {
            fts.Transaction = tx;
            fts.CommandText = "DELETE FROM memory_items_fts WHERE brain_id = $b AND memory_id = $id";
            fts.Parameters.AddWithValue("$b", brainId);
            fts.Parameters.AddWithValue("$id", memoryId);
            _ = await fts.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    public string[] SearchFtsIds(string brainId, string[] tokens, int limit = 32)
    {
        if (!IsEnabled || tokens.Length == 0 || !File.Exists(_dbPath))
        {
            return [];
        }

        var terms = tokens
            .Select(SanitizeFtsToken)
            .Where(static t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .Select(static t => $"\"{t}\"")
            .ToArray();
        if (terms.Length == 0)
        {
            return [];
        }

        EnsureInitialized();
        try
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT memory_id FROM memory_items_fts
                WHERE memory_items_fts MATCH $match AND brain_id = $b
                ORDER BY rank LIMIT $limit
                """;
            cmd.Parameters.AddWithValue("$match", string.Join(" OR ", terms));
            cmd.Parameters.AddWithValue("$b", brainId);
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 128));
            using var reader = cmd.ExecuteReader();
            var ids = new List<string>();
            while (reader.Read())
            {
                ids.Add(reader.GetString(0));
            }

            return [.. ids];
        }
        catch (SqliteException)
        {
            return [];
        }
    }

    private void EnsureInitialized()
    {
        if (_initialized) { return; }
        _gate.Wait();
        try
        {
            if (_initialized) { return; }
            Directory.CreateDirectory(_directory!);
            using var conn = OpenConnection();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = SchemaSql;
                _ = cmd.ExecuteNonQuery();
            }

            MigrateLegacyJsonIfNeeded(conn);
            _initialized = true;
        }
        finally { _gate.Release(); }
    }

    private async Task EnsureInitializedAsync(CancellationToken ct)
    {
        if (_initialized) { return; }
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_initialized) { return; }
            Directory.CreateDirectory(_directory!);
            await using var conn = await OpenConnectionAsync(ct).ConfigureAwait(false);
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = SchemaSql;
                _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            MigrateLegacyJsonIfNeeded(conn);
            _initialized = true;
        }
        finally { _gate.Release(); }
    }

    private void MigrateLegacyJsonIfNeeded(SqliteConnection conn)
    {
        if (!File.Exists(_legacyJsonPath)) { return; }
        using (var countCmd = conn.CreateCommand())
        {
            countCmd.CommandText = "SELECT COUNT(1) FROM memory_items";
            if (Convert.ToInt64(countCmd.ExecuteScalar()) > 0) { return; }
        }

        MemoryItem[] items;
        using (var stream = File.OpenRead(_legacyJsonPath))
        {
            items = JsonSerializer.Deserialize(stream, MemoryContractsJsonContext.Default.MemoryItemArray) ?? [];
        }

        using var tx = conn.BeginTransaction();
        foreach (var item in items)
        {
            var json = JsonSerializer.Serialize(item, MemoryContractsJsonContext.Default.MemoryItem);
            ExecuteUpsertAsync(conn, tx, item, json, CancellationToken.None).GetAwaiter().GetResult();
        }

        tx.Commit();
        File.Move(_legacyJsonPath, _legacyJsonPath + ".migrated", overwrite: true);
    }

    private static async Task ExecuteUpsertAsync(
        SqliteConnection conn, SqliteTransaction tx, MemoryItem item, string json, CancellationToken ct)
    {
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO memory_items (brain_id, memory_id, scope_id, kind, title, content, occurred_utc, payload_json)
                VALUES ($b, $id, $scope, $kind, $title, $content, $occ, $json)
                ON CONFLICT(brain_id, memory_id) DO UPDATE SET
                    scope_id = excluded.scope_id, kind = excluded.kind, title = excluded.title,
                    content = excluded.content, occurred_utc = excluded.occurred_utc, payload_json = excluded.payload_json
                """;
            cmd.Parameters.AddWithValue("$b", item.BrainId);
            cmd.Parameters.AddWithValue("$id", item.Id);
            cmd.Parameters.AddWithValue("$scope", item.ScopeId);
            cmd.Parameters.AddWithValue("$kind", (int)item.Kind);
            cmd.Parameters.AddWithValue("$title", item.Title);
            cmd.Parameters.AddWithValue("$content", item.Content);
            cmd.Parameters.AddWithValue("$occ", item.OccurredAt.ToString("O"));
            cmd.Parameters.AddWithValue("$json", json);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM memory_items_fts WHERE brain_id = $b AND memory_id = $id";
            del.Parameters.AddWithValue("$b", item.BrainId);
            del.Parameters.AddWithValue("$id", item.Id);
            _ = await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using var ins = conn.CreateCommand();
        ins.Transaction = tx;
        ins.CommandText = "INSERT INTO memory_items_fts (brain_id, memory_id, title, content) VALUES ($b, $id, $title, $content)";
        ins.Parameters.AddWithValue("$b", item.BrainId);
        ins.Parameters.AddWithValue("$id", item.Id);
        ins.Parameters.AddWithValue("$title", item.Title);
        ins.Parameters.AddWithValue("$content", item.Content);
        _ = await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout=5000;";
        _ = pragma.ExecuteNonQuery();
        return conn;
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout=5000;";
        _ = await pragma.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return conn;
    }

    private static string SanitizeFtsToken(string raw)
        => new(raw.Where(char.IsLetterOrDigit).ToArray());

    private const string SchemaSql = """
        PRAGMA journal_mode=WAL;
        PRAGMA synchronous=NORMAL;
        PRAGMA busy_timeout=5000;
        CREATE TABLE IF NOT EXISTS memory_items (
            brain_id TEXT NOT NULL,
            memory_id TEXT NOT NULL,
            scope_id TEXT NOT NULL,
            kind INTEGER NOT NULL,
            title TEXT NOT NULL,
            content TEXT NOT NULL,
            occurred_utc TEXT NOT NULL,
            payload_json TEXT NOT NULL,
            PRIMARY KEY (brain_id, memory_id)
        );
        CREATE VIRTUAL TABLE IF NOT EXISTS memory_items_fts USING fts5(
            brain_id UNINDEXED,
            memory_id UNINDEXED,
            title,
            content
        );
        """;
}
