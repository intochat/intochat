using IntoChat.Sdk.Memory;
using Orleans.Runtime;

namespace Qdrant.Software.Qdrant.Internal;

[GenerateSerializer]
internal sealed class QdrantVectorEntry
{
    [Id(0)] public string MemoryId { get; set; } = string.Empty;
    [Id(1)] public float[] Vector { get; set; } = [];
    [Id(2)] public string ScopeKey { get; set; } = "private";
    [Id(3)] public long CreatedUnixMs { get; set; }
}

[GenerateSerializer]
internal sealed class QdrantState
{
    [Id(0)] public Dictionary<string, QdrantVectorEntry> Entries { get; set; } = new(StringComparer.Ordinal);
}

[GrainType("qdrant.vector-index")]
internal sealed class QdrantIndex(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<QdrantState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses,
    TimeProvider clock)
    : Neuron<QdrantState>(state, synapses), IVectorIndex
{
    public async Task UpsertPointerAsync(string memoryId, float[] vector384, string scopeKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memoryId);
        State.Entries[memoryId] = new QdrantVectorEntry
        {
            MemoryId = memoryId,
            Vector = vector384,
            ScopeKey = scopeKey,
            CreatedUnixMs = clock.GetUtcNow().ToUnixTimeMilliseconds(),
        };
        await Store(State);
    }

    public Task<VectorPointerHit[]> SearchAsync(
        float[] queryVector384,
        string[] allowedScopes,
        int limit = 8,
        CancellationToken ct = default)
    {
        var allowed = allowedScopes is { Length: > 0 }
            ? new HashSet<string>(allowedScopes, StringComparer.Ordinal)
            : null;

        var matches = State.Entries.Values
            .Where(e => allowed is null || allowed.Contains(e.ScopeKey))
            .Select(e => new VectorPointerHit(e.MemoryId, e.ScopeKey, CosineSimilarity(queryVector384, e.Vector)))
            .OrderByDescending(static m => m.Score)
            .Take(Math.Clamp(limit, 1, 100))
            .ToArray();

        return Task.FromResult(matches);
    }

    public async Task DeleteAsync(string memoryId, CancellationToken ct = default)
    {
        if (State.Entries.Remove(memoryId))
        {
            await Store(State);
        }
    }

    private static float CosineSimilarity(float[] a, float[] b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0) { return 0f; }
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < len; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        var denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom > 0 ? (float)(dot / denom) : 0f;
    }
}
