using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics.Tensors;
using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Sdk.Memory;
using IntoChat.Telemetry;
using Microsoft.Extensions.VectorData;
using Npgsql;

namespace IntoChat.Software.Memory.Internal;

/// <summary>
/// MEVD (<see cref="VectorStore"/>) + <see cref="IVectorIndex"/> implementation backed by
/// PostgreSQL (<c>memory_vectors</c> with <c>pgvector</c> HNSW + <c>pg_trgm</c> when installed,
/// and <c>REAL[]</c> SIMD cosine fallback on vanilla PostgreSQL 18 / <c>pgrust</c>).
/// Falls back to in-memory storage when no <see cref="NpgsqlDataSource"/> is configured.
/// </summary>
internal sealed class PgVectorHybridStore(
    NpgsqlDataSource? dataSource = null,
    TimeProvider? clock = null) : VectorStore, IVectorIndex
{
    public const int Dimensions = 256;
    public const string TableName = "memory_vectors";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, VectorPointerEntry> _entries = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private volatile bool _initialized;
    private volatile bool _hasPgVector;

    public IReadOnlyDictionary<string, VectorPointerEntry> Snapshot => _entries;

    public bool HasPgVectorExtension => _hasPgVector;

    public async Task UpsertPointerAsync(string memoryId, float[] vector, string scopeKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memoryId);
        ArgumentNullException.ThrowIfNull(vector);
        var normalized = NormalizeTo256(vector);
        _entries[memoryId] = new VectorPointerEntry(memoryId, normalized, scopeKey);

        if (dataSource is not null)
        {
            await EnsureInitializedAsync(ct);
            await using var conn = await dataSource.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            if (_hasPgVector)
            {
                cmd.CommandText = """
                    INSERT INTO memory_vectors (memory_id, scope_key, vector_data, embedding, updated_utc)
                    VALUES (@id, @scope, @vec, @emb::vector, @updated)
                    ON CONFLICT (memory_id) DO UPDATE SET
                        scope_key = EXCLUDED.scope_key,
                        vector_data = EXCLUDED.vector_data,
                        embedding = EXCLUDED.embedding,
                        updated_utc = EXCLUDED.updated_utc
                    """;
                cmd.Parameters.AddWithValue("emb", FormatPgVectorLiteral(normalized));
            }
            else
            {
                cmd.CommandText = """
                    INSERT INTO memory_vectors (memory_id, scope_key, vector_data, updated_utc)
                    VALUES (@id, @scope, @vec, @updated)
                    ON CONFLICT (memory_id) DO UPDATE SET
                        scope_key = EXCLUDED.scope_key,
                        vector_data = EXCLUDED.vector_data,
                        updated_utc = EXCLUDED.updated_utc
                    """;
            }

            cmd.Parameters.AddWithValue("id", memoryId);
            cmd.Parameters.AddWithValue("scope", scopeKey);
            cmd.Parameters.AddWithValue("vec", normalized);
            cmd.Parameters.AddWithValue("updated", _clock.GetUtcNow());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        IntoChatTelemetry.MemoryVectorsPersisted.Add(1);
    }

    public async Task<VectorPointerHit[]> SearchAsync(float[] queryVector, string[] allowedScopes, int limit = 8, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(queryVector);
        var start = Stopwatch.GetTimestamp();
        var normalizedQuery = NormalizeTo256(queryVector);
        var take = Math.Max(1, limit);

        if (dataSource is not null)
        {
            await EnsureInitializedAsync(ct);
            var pgHits = await SearchPostgresAsync(normalizedQuery, allowedScopes ?? [], take, ct);
            IntoChatTelemetry.MemoryPgVectorSearchMs.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            return pgHits;
        }

        var scopeSet = new HashSet<string>(allowedScopes ?? [], StringComparer.OrdinalIgnoreCase);
        var hits = new List<VectorPointerHit>();
        foreach (var entry in _entries.Values)
        {
            if (scopeSet.Count > 0 && !scopeSet.Contains(entry.ScopeKey))
            {
                continue;
            }

            var score = CosineSimilarity(normalizedQuery, entry.Vector256);
            if (!float.IsNaN(score) && !float.IsInfinity(score))
            {
                hits.Add(new VectorPointerHit(entry.MemoryId, entry.ScopeKey, score));
            }
        }

        var ordered = hits
            .OrderByDescending(h => h.Score)
            .Take(take)
            .ToArray();
        IntoChatTelemetry.MemoryPgVectorSearchMs.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        return ordered;
    }

    public async Task DeleteAsync(string memoryId, CancellationToken ct = default)
    {
        _entries.TryRemove(memoryId, out _);
        if (dataSource is not null)
        {
            await EnsureInitializedAsync(ct);
            await using var conn = await dataSource.OpenConnectionAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM memory_vectors WHERE memory_id = @id";
            cmd.Parameters.AddWithValue("id", memoryId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    public static float[] EmbedDeterministic256(string text)
    {
        var vector = new float[Dimensions];
        if (string.IsNullOrWhiteSpace(text))
        {
            return vector;
        }

        var tokens = text.ToLowerInvariant().Split(
            [' ', '\t', '\r', '\n', '.', ',', ':', ';', '!', '?', '"', '\'', '(', ')'],
            StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            var hash = unchecked((uint)StringComparer.Ordinal.GetHashCode(token));
            var idx = (int)(hash % Dimensions);
            vector[idx] += 1.0f;
        }

        return L2Normalize(vector);
    }

    public static float[] NormalizeTo256(ReadOnlySpan<float> input)
    {
        var result = new float[Dimensions];
        var copyLen = Math.Min(input.Length, Dimensions);
        input[..copyLen].CopyTo(result);
        return L2Normalize(result);
    }

    [RequiresDynamicCode("VectorStore.GetCollection is not used; call IVectorIndex methods directly.")]
    [RequiresUnreferencedCode("VectorStore.GetCollection is not used; call IVectorIndex methods directly.")]
    public override VectorStoreCollection<TKey, TRecord> GetCollection<TKey, TRecord>(string name, VectorStoreCollectionDefinition? definition = null)
        => throw new NotSupportedException("Use IVectorIndex methods on PgVectorHybridStore.");

    public override VectorStoreCollection<object, Dictionary<string, object?>> GetDynamicCollection(string name, VectorStoreCollectionDefinition definition)
        => throw new NotSupportedException("Use IVectorIndex methods on PgVectorHybridStore.");

    public override async IAsyncEnumerable<string> ListCollectionNamesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return TableName;
    }

    public override Task<bool> CollectionExistsAsync(string name, CancellationToken cancellationToken = default)
        => Task.FromResult(string.Equals(name, TableName, StringComparison.OrdinalIgnoreCase));

    public override Task EnsureCollectionDeletedAsync(string name, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public override object? GetService(Type serviceType, object? serviceKey = null)
        => serviceType == typeof(PgVectorHybridStore) || serviceType == typeof(IVectorIndex) ? this : null;

    private async Task<VectorPointerHit[]> SearchPostgresAsync(
        float[] queryVector,
        string[] allowedScopes,
        int limit,
        CancellationToken ct)
    {
        await using var conn = await dataSource!.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        var hasScopes = allowedScopes.Length > 0;

        if (_hasPgVector)
        {
            cmd.CommandText = hasScopes
                ? """
                  SELECT memory_id, scope_key, 1.0 - (embedding <=> @emb::vector) AS score
                  FROM memory_vectors
                  WHERE scope_key = ANY(@scopes)
                  ORDER BY embedding <=> @emb::vector
                  LIMIT @lim
                  """
                : """
                  SELECT memory_id, scope_key, 1.0 - (embedding <=> @emb::vector) AS score
                  FROM memory_vectors
                  ORDER BY embedding <=> @emb::vector
                  LIMIT @lim
                  """;
            cmd.Parameters.AddWithValue("emb", FormatPgVectorLiteral(queryVector));
            if (hasScopes)
            {
                cmd.Parameters.AddWithValue("scopes", allowedScopes);
            }

            cmd.Parameters.AddWithValue("lim", limit);
            var hits = new List<VectorPointerHit>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                hits.Add(new VectorPointerHit(reader.GetString(0), reader.GetString(1), reader.GetDouble(2)));
            }

            return hits.ToArray();
        }
        else
        {
            cmd.CommandText = hasScopes
                ? "SELECT memory_id, scope_key, vector_data FROM memory_vectors WHERE scope_key = ANY(@scopes)"
                : "SELECT memory_id, scope_key, vector_data FROM memory_vectors";
            if (hasScopes)
            {
                cmd.Parameters.AddWithValue("scopes", allowedScopes);
            }

            var hits = new List<VectorPointerHit>();
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var id = reader.GetString(0);
                var scope = reader.GetString(1);
                var vec = reader.GetFieldValue<float[]>(2);
                var score = CosineSimilarity(queryVector, vec);
                if (!float.IsNaN(score) && !float.IsInfinity(score))
                {
                    hits.Add(new VectorPointerHit(id, scope, score));
                }
            }

            return hits
                .OrderByDescending(h => h.Score)
                .Take(limit)
                .ToArray();
        }
    }

    private async Task EnsureInitializedAsync(CancellationToken ct)
    {
        if (_initialized || dataSource is null)
        {
            return;
        }

        await _initGate.WaitAsync(ct);
        try
        {
            if (_initialized)
            {
                return;
            }

            await using var conn = await dataSource.OpenConnectionAsync(ct);

            // Probe pgvector extension (available on pgvector/pgvector:pg18; gracefully skipped on vanilla postgres:18).
            try
            {
                await using var extCmd = conn.CreateCommand();
                extCmd.CommandText = "CREATE EXTENSION IF NOT EXISTS vector;";
                await extCmd.ExecuteNonQueryAsync(ct);
                _hasPgVector = true;
            }
            catch (PostgresException)
            {
                _hasPgVector = false;
            }

            // Probe pg_trgm for hybrid lexical/trigram search.
            try
            {
                await using var trgmCmd = conn.CreateCommand();
                trgmCmd.CommandText = "CREATE EXTENSION IF NOT EXISTS pg_trgm;";
                await trgmCmd.ExecuteNonQueryAsync(ct);
            }
            catch (PostgresException)
            {
                // Optional on minimal pgrust builds.
            }

            await using var ddlCmd = conn.CreateCommand();
            ddlCmd.CommandText = _hasPgVector
                ? """
                  CREATE TABLE IF NOT EXISTS memory_vectors (
                      memory_id TEXT PRIMARY KEY,
                      scope_key TEXT NOT NULL,
                      vector_data REAL[] NOT NULL,
                      embedding vector(256) NOT NULL,
                      updated_utc TIMESTAMPTZ NOT NULL
                  );
                  CREATE INDEX IF NOT EXISTS ix_memory_vectors_scope ON memory_vectors (scope_key);
                  CREATE INDEX IF NOT EXISTS ix_memory_vectors_hnsw ON memory_vectors USING hnsw (embedding vector_cosine_ops);
                  """
                : """
                  CREATE TABLE IF NOT EXISTS memory_vectors (
                      memory_id TEXT PRIMARY KEY,
                      scope_key TEXT NOT NULL,
                      vector_data REAL[] NOT NULL,
                      updated_utc TIMESTAMPTZ NOT NULL
                  );
                  CREATE INDEX IF NOT EXISTS ix_memory_vectors_scope ON memory_vectors (scope_key);
                  """;
            await ddlCmd.ExecuteNonQueryAsync(ct);
            _initialized = true;
        }
        finally
        {
            _initGate.Release();
        }
    }

    private static string FormatPgVectorLiteral(float[] vector)
    {
        var sb = new StringBuilder(vector.Length * 8 + 2);
        sb.Append('[');
        for (var i = 0; i < vector.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            sb.Append(vector[i].ToString("G7", CultureInfo.InvariantCulture));
        }

        sb.Append(']');
        return sb.ToString();
    }

    private static float[] L2Normalize(float[] vector)
    {
        var norm = MathF.Sqrt(TensorPrimitives.Dot(vector, vector));
        if (norm > 0f)
        {
            TensorPrimitives.Divide(vector, norm, vector);
        }

        return vector;
    }

    private static float CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length == b.Length && a.Length > 0)
        {
            return TensorPrimitives.CosineSimilarity(a, b);
        }

        return 0f;
    }

    Task INeuron.Fire(Impulse<Signal> impulse) => Task.CompletedTask;
    IAsyncEnumerable<Impulse<Signal>> INeuron.Propagate(Impulse<Signal> impulse, CancellationToken ct) => AsyncEnumerable.Empty<Impulse<Signal>>();
    Task INeuron.Connect(SynapseEdge edge, CancellationToken ct) => Task.CompletedTask;
    Task INeuron.Disconnect(SynapseId synapseId, CancellationToken ct) => Task.CompletedTask;
    ValueTask<SynapseEdge[]> INeuron.Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());
    Task INeuron.Reinforce(CauseId cause, Outcome outcome, CancellationToken ct) => Task.CompletedTask;

    internal sealed record VectorPointerEntry(string MemoryId, float[] Vector256, string ScopeKey);
}
