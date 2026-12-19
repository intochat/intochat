using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.Infrastructure.Storage;

public sealed record AtomicOutboxEvent(string EventId, string Topic, byte[] Payload);

public sealed record AtomicBrainCommitNode(
    string CommitHash,
    string ParentHash,
    string AuthorId,
    long TimestampUtcMs);

public sealed record AtomicTurnCommitRequest(
    string NeuronId,
    byte[] StatePayload,
    long StateVersion,
    IReadOnlyList<AtomicOutboxEvent> OutboxEvents,
    string CursorName,
    string CursorValue,
    AtomicBrainCommitNode CommitNode);

public sealed record StoredNeuronState(string NeuronId, byte[] StatePayload, long StateVersion);

public sealed class AtomicSqliteNeuronStore(string databasePath)
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Pooling = false
    }.ToString();

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=NORMAL;
            CREATE TABLE IF NOT EXISTS neuron_state (
                neuron_id TEXT PRIMARY KEY,
                state_payload BLOB NOT NULL,
                state_version INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS outbox_events (
                event_id TEXT PRIMARY KEY,
                topic TEXT NOT NULL,
                payload BLOB NOT NULL,
                dispatched INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS sync_cursor (
                cursor_name TEXT PRIMARY KEY,
                cursor_value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS brain_commit_nodes (
                commit_hash TEXT PRIMARY KEY,
                parent_hash TEXT NOT NULL,
                author_id TEXT NOT NULL,
                timestamp_utc_ms INTEGER NOT NULL
            );
            """;
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<string> GetJournalModeAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToString(result) ?? string.Empty;
    }

    public async Task CommitTurnAsync(AtomicTurnCommitRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        try
        {
            await UpsertNeuronStateAsync(connection, transaction, request, ct).ConfigureAwait(false);
            await InsertOutboxEventsAsync(connection, transaction, request.OutboxEvents, ct).ConfigureAwait(false);
            await UpsertSyncCursorAsync(connection, transaction, request.CursorName, request.CursorValue, ct).ConfigureAwait(false);
            await InsertCommitNodeAsync(connection, transaction, request.CommitNode, ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await transaction.RollbackAsync(ct).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<StoredNeuronState?> ReadStateAsync(string neuronId, CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT neuron_id, state_payload, state_version FROM neuron_state WHERE neuron_id = $id;";
        _ = cmd.Parameters.AddWithValue("$id", neuronId);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        return new StoredNeuronState(
            reader.GetString(0),
            (byte[])reader.GetValue(1),
            reader.GetInt64(2));
    }

    public async Task<IReadOnlyList<AtomicOutboxEvent>> ReadPendingOutboxAsync(CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT event_id, topic, payload FROM outbox_events WHERE dispatched = 0 ORDER BY rowid ASC;";
        var results = new List<AtomicOutboxEvent>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            results.Add(new AtomicOutboxEvent(
                reader.GetString(0),
                reader.GetString(1),
                (byte[])reader.GetValue(2)));
        }

        return results;
    }

    public async Task<string?> ReadSyncCursorAsync(string cursorName, CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT cursor_value FROM sync_cursor WHERE cursor_name = $name;";
        _ = cmd.Parameters.AddWithValue("$name", cursorName);
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result is null or DBNull ? null : Convert.ToString(result);
    }

    public async Task<AtomicBrainCommitNode?> ReadCommitNodeAsync(string commitHash, CancellationToken ct = default)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT commit_hash, parent_hash, author_id, timestamp_utc_ms
            FROM brain_commit_nodes
            WHERE commit_hash = $hash;
            """;
        _ = cmd.Parameters.AddWithValue("$hash", commitHash);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        return new AtomicBrainCommitNode(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetInt64(3));
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        return connection;
    }

    private static async Task UpsertNeuronStateAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        AtomicTurnCommitRequest request,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO neuron_state (neuron_id, state_payload, state_version)
            VALUES ($id, $payload, $version)
            ON CONFLICT(neuron_id) DO UPDATE SET
                state_payload = excluded.state_payload,
                state_version = excluded.state_version;
            """;
        _ = cmd.Parameters.AddWithValue("$id", request.NeuronId);
        _ = cmd.Parameters.AddWithValue("$payload", request.StatePayload);
        _ = cmd.Parameters.AddWithValue("$version", request.StateVersion);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertOutboxEventsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<AtomicOutboxEvent> events,
        CancellationToken ct)
    {
        foreach (var item in events)
        {
            await using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                INSERT INTO outbox_events (event_id, topic, payload, dispatched)
                VALUES ($id, $topic, $payload, 0);
                """;
            _ = cmd.Parameters.AddWithValue("$id", item.EventId);
            _ = cmd.Parameters.AddWithValue("$topic", item.Topic);
            _ = cmd.Parameters.AddWithValue("$payload", item.Payload);
            _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task UpsertSyncCursorAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string cursorName,
        string cursorValue,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO sync_cursor (cursor_name, cursor_value)
            VALUES ($name, $value)
            ON CONFLICT(cursor_name) DO UPDATE SET cursor_value = excluded.cursor_value;
            """;
        _ = cmd.Parameters.AddWithValue("$name", cursorName);
        _ = cmd.Parameters.AddWithValue("$value", cursorValue);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task InsertCommitNodeAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        AtomicBrainCommitNode node,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO brain_commit_nodes (commit_hash, parent_hash, author_id, timestamp_utc_ms)
            VALUES ($hash, $parent, $author, $ts);
            """;
        _ = cmd.Parameters.AddWithValue("$hash", node.CommitHash);
        _ = cmd.Parameters.AddWithValue("$parent", node.ParentHash);
        _ = cmd.Parameters.AddWithValue("$author", node.AuthorId);
        _ = cmd.Parameters.AddWithValue("$ts", node.TimestampUtcMs);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
