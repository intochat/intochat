using System.Text.Json;
using IntoChat.Chat;
using Npgsql;
using NpgsqlTypes;

namespace IntoChat.Host.Persistence;

public sealed class PostgresConversationStore(NpgsqlDataSource dataSource) : IConversationStore
{
    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS intochat_conversation_entries
        (
            brain_id        text   NOT NULL,
            conversation_id text   NOT NULL,
            entry_id        text   NOT NULL,
            revision        bigint NOT NULL,
            payload         jsonb  NOT NULL,
            PRIMARY KEY (brain_id, conversation_id, entry_id)
        );
        CREATE INDEX IF NOT EXISTS ix_intochat_conv_entries_rev
            ON intochat_conversation_entries (brain_id, conversation_id, revision);
        """;

    private static readonly ChatJsonContext JsonContext = new(new JsonSerializerOptions(ChatJsonContext.Default.Options)
    {
        AllowOutOfOrderMetadataProperties = true,
    });

    private volatile bool _initialized;

    public async ValueTask<LoggedEntry> AppendAsync(
        BrainId brain, ConversationId conversation, long revision, ConversationEntry entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(entry, JsonContext.ConversationEntry);
        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO intochat_conversation_entries (brain_id, conversation_id, entry_id, revision, payload)
            VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (brain_id, conversation_id, entry_id) DO UPDATE
                SET revision = EXCLUDED.revision, payload = EXCLUDED.payload;
            """);
        _ = cmd.Parameters.AddWithValue(brain.Value);
        _ = cmd.Parameters.AddWithValue(conversation.Value);
        _ = cmd.Parameters.AddWithValue(entry.Id.Value);
        _ = cmd.Parameters.AddWithValue(revision);
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = json, NpgsqlDbType = NpgsqlDbType.Jsonb });
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return new LoggedEntry(revision, entry);
    }

    public async ValueTask<LoggedEntry[]> ReadAsync(
        BrainId brain, ConversationId conversation, long? sinceRevision = null, int? limit = null, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        var sql = sinceRevision is not null
            ? "SELECT revision, payload::text FROM intochat_conversation_entries WHERE brain_id = $1 AND conversation_id = $2 AND revision > $3 ORDER BY revision ASC, ctid ASC"
            : "SELECT revision, payload::text FROM intochat_conversation_entries WHERE brain_id = $1 AND conversation_id = $2 ORDER BY revision ASC, ctid ASC";
        if (limit is > 0)
        {
            sql += $" LIMIT {limit.Value}";
        }

        await using var cmd = dataSource.CreateCommand(sql);
        _ = cmd.Parameters.AddWithValue(brain.Value);
        _ = cmd.Parameters.AddWithValue(conversation.Value);
        if (sinceRevision is { } rev)
        {
            _ = cmd.Parameters.AddWithValue(rev);
        }

        var list = new List<LoggedEntry>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var revVal = reader.GetInt64(0);
            var payload = reader.GetString(1);
            if (JsonSerializer.Deserialize(payload, JsonContext.ConversationEntry) is { } entry)
            {
                list.Add(new LoggedEntry(revVal, entry));
            }
        }

        return [.. list];
    }

    public async ValueTask<LoggedEntry?> UpdateSaidAsync(
        BrainId brain, ConversationId conversation, EntryId target, long nextRevision, Func<Said, Said> mutate, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var select = dataSource.CreateCommand("""
            SELECT payload::text FROM intochat_conversation_entries
            WHERE brain_id = $1 AND conversation_id = $2 AND entry_id = $3;
            """);
        _ = select.Parameters.AddWithValue(brain.Value);
        _ = select.Parameters.AddWithValue(conversation.Value);
        _ = select.Parameters.AddWithValue(target.Value);
        var raw = await select.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        var existing = JsonSerializer.Deserialize(raw, JsonContext.ConversationEntry);
        if (existing is not Said said)
        {
            return null;
        }

        var updated = mutate(said);
        var json = JsonSerializer.Serialize<ConversationEntry>(updated, JsonContext.ConversationEntry);
        await using var update = dataSource.CreateCommand("""
            UPDATE intochat_conversation_entries
            SET revision = $4, payload = $5
            WHERE brain_id = $1 AND conversation_id = $2 AND entry_id = $3;
            """);
        _ = update.Parameters.AddWithValue(brain.Value);
        _ = update.Parameters.AddWithValue(conversation.Value);
        _ = update.Parameters.AddWithValue(target.Value);
        _ = update.Parameters.AddWithValue(nextRevision);
        _ = update.Parameters.Add(new NpgsqlParameter { Value = json, NpgsqlDbType = NpgsqlDbType.Jsonb });
        _ = await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return new LoggedEntry(nextRevision, updated);
    }

    private async ValueTask EnsureSchemaAsync(CancellationToken ct)
    {
        if (_initialized) { return; }
        await using var cmd = dataSource.CreateCommand(SchemaSql);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        _initialized = true;
    }
}
