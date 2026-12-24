using System.Numerics.Tensors;
using IntoChat.Memory;
using Npgsql;
using NpgsqlTypes;

namespace IntoChat.Persistence.Memory;

public sealed class PostgresMemoryStore(NpgsqlDataSource dataSource) : IMemoryStore
{
    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS intochat_memories (
            brain_id TEXT NOT NULL,
            id TEXT NOT NULL,
            scope_id TEXT NOT NULL,
            kind INT NOT NULL,
            title TEXT NOT NULL,
            content TEXT NOT NULL,
            info_cid TEXT NULL,
            importance INT NOT NULL,
            occurred_at TIMESTAMPTZ NOT NULL,
            embedding REAL[] NULL,
            redacted BOOLEAN NOT NULL DEFAULT FALSE,
            tsv TSVECTOR GENERATED ALWAYS AS (to_tsvector('simple', coalesce(title, '') || ' ' || coalesce(content, ''))) STORED,
            PRIMARY KEY (brain_id, id)
        );
        CREATE INDEX IF NOT EXISTS ix_intochat_memories_scope ON intochat_memories (brain_id, scope_id, occurred_at DESC);
        CREATE INDEX IF NOT EXISTS ix_intochat_memories_tsv ON intochat_memories USING GIN (tsv);
        """;

    private int _schemaReady;

    public async Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO intochat_memories
                (brain_id, id, scope_id, kind, title, content, info_cid, importance, occurred_at, embedding, redacted)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
            ON CONFLICT (brain_id, id) DO UPDATE SET
                scope_id = EXCLUDED.scope_id,
                kind = EXCLUDED.kind,
                title = EXCLUDED.title,
                content = EXCLUDED.content,
                info_cid = EXCLUDED.info_cid,
                importance = EXCLUDED.importance,
                occurred_at = EXCLUDED.occurred_at,
                embedding = EXCLUDED.embedding,
                redacted = EXCLUDED.redacted
            """, conn);
        BindUpsertParameters(cmd, item);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return item.Id;
    }

    public async Task<bool> DeleteAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("DELETE FROM intochat_memories WHERE brain_id = $1 AND id = $2", conn);
        _ = cmd.Parameters.AddWithValue(brainId);
        _ = cmd.Parameters.AddWithValue(memoryId);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
    }

    public async Task<MemoryItem?> GetAsync(string brainId, string memoryId, string[] allowedScopes, CancellationToken ct = default)
    {
        if (allowedScopes is null) { return null; }
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            SELECT id, brain_id, scope_id, kind, title, content, info_cid, importance, occurred_at, embedding, redacted
            FROM intochat_memories
            WHERE brain_id = $1 AND id = $2 AND (cardinality($3::text[]) = 0 OR scope_id = ANY($3))
            LIMIT 1
            """, conn);
        _ = cmd.Parameters.AddWithValue(brainId);
        _ = cmd.Parameters.AddWithValue(memoryId);
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = allowedScopes, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadItem(reader) : null;
    }

    public async Task<MemorySearchResult[]> SearchAsync(MemorySearchQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.AllowedScopes is null) { return []; }
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        var limit = Math.Clamp(query.Limit, 1, 64);
        var candidateLimit = Math.Max(limit * 4, 32);

        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = BuildSearchCommand(conn, query, candidateLimit);
        var candidates = new List<(MemoryItem Item, double Lexical)>();
        await using (var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                candidates.Add((ReadItem(reader), reader.GetDouble(11)));
            }
        }

        return
        [
            .. candidates
                .Select(c => new MemorySearchResult(c.Item, CombineScore(c.Item, c.Lexical, query.QueryEmbedding)))
                .OrderByDescending(static r => r.Score)
                .ThenByDescending(static r => r.Item.Importance)
                .Take(limit),
        ];
    }

    public async Task<MemoryItem[]> ListByKindAsync(string brainId, string[] allowedScopes, MemoryKind kind, int limit = 32, CancellationToken ct = default)
    {
        if (allowedScopes is null) { return []; }
        await EnsureSchemaAsync(ct).ConfigureAwait(false);
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            SELECT id, brain_id, scope_id, kind, title, content, info_cid, importance, occurred_at, embedding, redacted
            FROM intochat_memories
            WHERE brain_id = $1 AND kind = $2 AND (cardinality($3::text[]) = 0 OR scope_id = ANY($3))
            ORDER BY importance DESC, occurred_at DESC
            LIMIT $4
            """, conn);
        _ = cmd.Parameters.AddWithValue(brainId);
        _ = cmd.Parameters.AddWithValue((int)kind);
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = allowedScopes, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        _ = cmd.Parameters.AddWithValue(Math.Clamp(limit, 1, 128));

        var items = new List<MemoryItem>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(ReadItem(reader));
        }

        return [.. items];
    }

    private async Task EnsureSchemaAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _schemaReady) == 1) { return; }
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(SchemaSql, conn);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        Volatile.Write(ref _schemaReady, 1);
    }

    private static void BindUpsertParameters(NpgsqlCommand cmd, MemoryItem item)
    {
        _ = cmd.Parameters.AddWithValue(item.BrainId);
        _ = cmd.Parameters.AddWithValue(item.Id);
        _ = cmd.Parameters.AddWithValue(item.ScopeId);
        _ = cmd.Parameters.AddWithValue((int)item.Kind);
        _ = cmd.Parameters.AddWithValue(item.Title);
        _ = cmd.Parameters.AddWithValue(item.Content);
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)item.InformationCid ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        _ = cmd.Parameters.AddWithValue(item.Importance);
        _ = cmd.Parameters.AddWithValue(item.OccurredAt);
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)item.Embedding ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Real });
        _ = cmd.Parameters.AddWithValue(item.Redacted);
    }

    private static NpgsqlCommand BuildSearchCommand(NpgsqlConnection conn, MemorySearchQuery query, int candidateLimit)
    {
        var hasEmbedding = query.QueryEmbedding is { Length: > 0 };
        var cmd = new NpgsqlCommand("""
            SELECT id, brain_id, scope_id, kind, title, content, info_cid, importance, occurred_at, embedding, redacted,
                   CASE WHEN $6 = '' THEN 0.1 ELSE ts_rank_cd(tsv, plainto_tsquery('simple', $6)) END AS lex_score
            FROM intochat_memories
            WHERE brain_id = $1
              AND (cardinality($2::text[]) = 0 OR scope_id = ANY($2))
              AND ($3::timestamptz IS NULL OR occurred_at >= $3)
              AND ($4::timestamptz IS NULL OR occurred_at <= $4)
              AND ($5::text IS NULL OR title ILIKE '%' || $5 || '%' OR content ILIKE '%' || $5 || '%')
              AND ($6 = '' OR $8 OR tsv @@ plainto_tsquery('simple', $6))
            ORDER BY lex_score DESC, importance DESC, occurred_at DESC
            LIMIT $7
            """, conn);
        _ = cmd.Parameters.AddWithValue(query.BrainId);
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = query.AllowedScopes, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)query.FromUtc ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)query.ToUtc ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = string.IsNullOrWhiteSpace(query.Person) ? DBNull.Value : query.Person.Trim(), NpgsqlDbType = NpgsqlDbType.Text });
        _ = cmd.Parameters.AddWithValue(query.Text?.Trim() ?? string.Empty);
        _ = cmd.Parameters.AddWithValue(candidateLimit);
        _ = cmd.Parameters.AddWithValue(hasEmbedding);
        return cmd;
    }

    private static MemoryItem ReadItem(NpgsqlDataReader reader)
        => new(
            Id: reader.GetString(0),
            BrainId: reader.GetString(1),
            ScopeId: reader.GetString(2),
            Kind: (MemoryKind)reader.GetInt32(3),
            Title: reader.GetString(4),
            Content: reader.GetString(5),
            InformationCid: reader.IsDBNull(6) ? null : reader.GetString(6),
            Importance: reader.GetInt32(7),
            OccurredAt: reader.GetFieldValue<DateTimeOffset>(8),
            Embedding: reader.IsDBNull(9) ? null : reader.GetFieldValue<float[]>(9),
            Redacted: reader.GetBoolean(10));

    private static double CombineScore(MemoryItem item, double lexical, float[]? queryEmbedding)
    {
        var semantic = 0.0;
        if (item.Embedding is { Length: > 0 } a && queryEmbedding is { Length: > 0 } b && a.Length == b.Length)
        {
            var sim = TensorPrimitives.CosineSimilarity(a, b);
            semantic = float.IsFinite(sim) ? Math.Max(0, sim) : 0;
        }

        return (semantic * 0.65) + (lexical * 0.35) + (Math.Clamp(item.Importance, 1, 10) * 0.01);
    }
}
