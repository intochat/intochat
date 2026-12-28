using System.Collections.Concurrent;
using System.Numerics.Tensors;
using IntoChat.Sdk.Memory;

namespace IntoChat.Software.Memory.Internal;

internal sealed class SqliteVectorIndex : IVectorIndex
{
    public const int Dimensions = 384;

    private readonly ConcurrentDictionary<string, VectorPointerEntry> _entries = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, VectorPointerEntry> Snapshot => _entries;

    public Task UpsertPointerAsync(string memoryId, float[] vector384, string scopeKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memoryId);
        ArgumentNullException.ThrowIfNull(vector384);
        if (vector384.Length != Dimensions)
        {
            throw new ArgumentException($"Expected {Dimensions}-D vector, got {vector384.Length}.", nameof(vector384));
        }

        _entries[memoryId] = new VectorPointerEntry(memoryId, (float[])vector384.Clone(), scopeKey);
        return Task.CompletedTask;
    }

    public Task<VectorPointerHit[]> SearchAsync(float[] queryVector384, string[] allowedScopes, int limit = 8, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(queryVector384);
        var scopeSet = new HashSet<string>(allowedScopes ?? [], StringComparer.OrdinalIgnoreCase);

        var hits = new List<VectorPointerHit>();
        foreach (var entry in _entries.Values)
        {
            if (scopeSet.Count > 0 && !scopeSet.Contains(entry.ScopeKey))
            {
                continue;
            }

            var score = CosineSimilarity(queryVector384, entry.Vector384);
            if (!float.IsNaN(score) && !float.IsInfinity(score))
            {
                hits.Add(new VectorPointerHit(entry.MemoryId, entry.ScopeKey, score));
            }
        }

        var ordered = hits
            .OrderByDescending(h => h.Score)
            .Take(Math.Max(1, limit))
            .ToArray();
        return Task.FromResult(ordered);
    }

    public Task DeleteAsync(string memoryId, CancellationToken ct = default)
    {
        _entries.TryRemove(memoryId, out _);
        return Task.CompletedTask;
    }

    public static float[] EmbedDeterministic384(string text)
    {
        var vector = new float[Dimensions];
        if (string.IsNullOrWhiteSpace(text))
        {
            return vector;
        }

        var tokens = text.ToLowerInvariant().Split([' ', '\t', '\r', '\n', '.', ',', ':', ';', '!', '?', '"', '\'', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            var hash = unchecked((uint)StringComparer.Ordinal.GetHashCode(token));
            var idx = (int)(hash % Dimensions);
            vector[idx] += 1.0f;
        }

        var norm = MathF.Sqrt(Dot(vector, vector));
        if (norm > 0f)
        {
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] /= norm;
            }
        }

        return vector;
    }

    private static float CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length == b.Length && a.Length > 0)
        {
            return TensorPrimitives.CosineSimilarity(a, b);
        }

        var denom = MathF.Sqrt(Dot(a, a)) * MathF.Sqrt(Dot(b, b));
        return denom > 0f ? Dot(a, b) / denom : 0f;
    }

    private static float Dot(float[] a, float[] b)
    {
        var sum = 0f;
        var len = Math.Min(a.Length, b.Length);
        for (var i = 0; i < len; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }

    Task INeuron.Fire(Impulse<Signal> impulse) => Task.CompletedTask;
    IAsyncEnumerable<Impulse<Signal>> INeuron.Propagate(Impulse<Signal> impulse, CancellationToken ct) => AsyncEnumerable.Empty<Impulse<Signal>>();
    Task INeuron.Connect(SynapseEdge edge, CancellationToken ct) => Task.CompletedTask;
    Task INeuron.Disconnect(SynapseId synapseId, CancellationToken ct) => Task.CompletedTask;
    ValueTask<SynapseEdge[]> INeuron.Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());
    Task INeuron.Reinforce(CauseId cause, Outcome outcome, CancellationToken ct) => Task.CompletedTask;

    internal sealed record VectorPointerEntry(string MemoryId, float[] Vector384, string ScopeKey);
}
