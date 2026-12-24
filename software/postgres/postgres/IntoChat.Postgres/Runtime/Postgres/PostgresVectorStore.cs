using System.Numerics.Tensors;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Host.Storage;
using IntoChat.State;
using Npgsql;
using NpgsqlTypes;

namespace IntoChat.Persistence.Postgres;

[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
internal sealed partial class PostgresVectorJsonContext : JsonSerializerContext;

public sealed class PostgresVectorStore(NpgsqlDataSource dataSource) : IBrainVectorStore
{
    public async ValueTask UpsertBatchAsync(
        BrainId brain,
        string collection,
        IReadOnlyList<VectorCompassEntry> entries,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0) { return; }

        var brainId = NormalizeBrainId(brain);
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var batch = new NpgsqlBatch(conn);

        foreach (var e in entries)
        {
            var cmd = new NpgsqlBatchCommand("""
                INSERT INTO brain_vectors
                    (brain_id, collection, entry_id, kind, title, body_text, body_tsv, embedding, occurred_at_ms, metadata_json, inhibited_at_ms)
                VALUES
                    ($1, $2, $3, $4, $5, $6, to_tsvector('simple', coalesce($5, '') || ' ' || coalesce($6, '')), $7, $8, $9, NULL)
                ON CONFLICT (brain_id, collection, entry_id) DO UPDATE SET
                    kind = EXCLUDED.kind,
                    title = EXCLUDED.title,
                    body_text = EXCLUDED.body_text,
                    body_tsv = EXCLUDED.body_tsv,
                    embedding = EXCLUDED.embedding,
                    occurred_at_ms = EXCLUDED.occurred_at_ms,
                    metadata_json = EXCLUDED.metadata_json,
                    inhibited_at_ms = NULL
                """);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Text, brainId);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Text, collection);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Text, e.EntryId);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Text, e.Kind);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Text, e.Title);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Text, e.Text);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Array | NpgsqlDbType.Real, e.Vector ?? []);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Bigint, e.OccurredAtUnixMs);
            cmd.Parameters.AddWithValue(NpgsqlDbType.Text, SerializeMetadata(e.Metadata));
            batch.BatchCommands.Add(cmd);
        }

        await batch.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask<IReadOnlyList<VectorCompassHit>> SearchTopKAsync(
        BrainId brain,
        string? collection,
        ReadOnlyMemory<float> queryVector,
        string? lexicalQuery,
        VectorCompassFilter? filter,
        int topK,
        CancellationToken ct = default)
    {
        if (topK <= 0) { return []; }

        var brainId = NormalizeBrainId(brain);
        var queryText = lexicalQuery?.Trim() ?? string.Empty;
        await using var conn = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT entry_id, collection, kind, title, body_text, embedding, occurred_at_ms, metadata_json,
                   CASE WHEN $3 = '' THEN 0.0::double precision
                        ELSE ts_rank_cd(body_tsv, plainto_tsquery('simple', $3))::double precision END AS lexical_score
            FROM brain_vectors
            WHERE brain_id = $1
              AND inhibited_at_ms IS NULL
              AND ($2::text IS NULL OR collection = $2)
              AND ($4::text IS NULL OR kind = $4)
              AND ($5::bigint IS NULL OR occurred_at_ms >= $5)
              AND ($6::bigint IS NULL OR occurred_at_ms <= $6)
            """;
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = brainId, NpgsqlDbType = NpgsqlDbType.Text });
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)collection ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = queryText, NpgsqlDbType = NpgsqlDbType.Text });
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filter?.Kind ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filter?.FromUnixMs ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        _ = cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filter?.ToUnixMs ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });

        var candidates = new List<(VectorCompassHit Hit, double Dense, double Lexical)>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var metadata = DeserializeMetadata(reader.IsDBNull(7) ? null : reader.GetString(7));
            if (!MatchesTagFilter(metadata, filter)) { continue; }

            var embedding = reader.IsDBNull(5) ? [] : reader.GetFieldValue<float[]>(5);
            var dense = ComputePositiveCosine(queryVector.Span, embedding);
            var lexical = reader.GetDouble(8);
            var hit = new VectorCompassHit(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                0.0,
                reader.GetInt64(6),
                metadata);
            candidates.Add((hit, dense, lexical));
        }

        return [.. ReciprocalRankFusion.Fuse(candidates)
            .OrderByDescending(static x => x.Score)
            .Take(topK)
            .Select(static x => x.Item with { Score = x.Score })];
    }

    public async ValueTask InhibitEntryAsync(BrainId brain, string entryId, long inhibitedAtUnixMs, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        await using var cmd = dataSource.CreateCommand("""
            UPDATE brain_vectors
            SET inhibited_at_ms = $3
            WHERE brain_id = $1 AND entry_id = $2
            """);
        cmd.Parameters.AddWithValue(NormalizeBrainId(brain));
        cmd.Parameters.AddWithValue(entryId);
        cmd.Parameters.AddWithValue(inhibitedAtUnixMs);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static double ComputePositiveCosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.IsEmpty || b.IsEmpty || a.Length != b.Length) { return 0.0; }
        var sim = TensorPrimitives.CosineSimilarity(a, b);
        return float.IsNaN(sim) || sim <= 0f ? 0.0 : sim;
    }

    private static bool MatchesTagFilter(IReadOnlyDictionary<string, string>? metadata, VectorCompassFilter? filter)
    {
        if (string.IsNullOrWhiteSpace(filter?.RequiredTagKey)) { return true; }
        if (metadata is null || !metadata.TryGetValue(filter.RequiredTagKey, out var actual)) { return false; }
        return filter.RequiredTagValue is null || string.Equals(actual, filter.RequiredTagValue, StringComparison.OrdinalIgnoreCase);
    }

    private static string SerializeMetadata(IReadOnlyDictionary<string, string>? metadata)
        => metadata is { Count: > 0 }
            ? JsonSerializer.Serialize(metadata, PostgresVectorJsonContext.Default.IReadOnlyDictionaryStringString)
            : "{}";

    private static IReadOnlyDictionary<string, string>? DeserializeMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "{}") { return null; }
        return JsonSerializer.Deserialize(json, PostgresVectorJsonContext.Default.DictionaryStringString);
    }

    private static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
}
