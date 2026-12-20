using System.Numerics.Tensors;
using IntoChat.OS.Contracts.Decisions;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Venn;

namespace IntoChat.OS.Modules.AI.Decisions;

internal sealed class BoundedDomainCache<TValue>(int maxEntries = 128)
{
    private readonly Dictionary<string, TValue> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _insertionOrder = new();
    private readonly Dictionary<string, long> _sequence = new(StringComparer.OrdinalIgnoreCase);
    private long _nextSeq;

    public void Clear()
    {
        _entries.Clear();
        _insertionOrder.Clear();
        _sequence.Clear();
    }

    public bool TryGetValue(string key, out TValue value) => _entries.TryGetValue(key, out value!);
    public TValue GetValueOrDefault(string key, TValue fallback) => _entries.TryGetValue(key, out var val) ? val : fallback;
    public IEnumerable<KeyValuePair<string, TValue>> Items => _entries;
    public long SequenceOf(string key) => _sequence.GetValueOrDefault(key, -1L);

    public void Set(string key, TValue value)
    {
        if (_entries.ContainsKey(key)) { _entries[key] = value; _sequence[key] = ++_nextSeq; return; }
        while (_entries.Count >= maxEntries && _insertionOrder.TryDequeue(out var oldest)) { _entries.Remove(oldest); _sequence.Remove(oldest); }
        _entries[key] = value;
        _sequence[key] = ++_nextSeq;
        _insertionOrder.Enqueue(key);
    }

    public TValue GetOrAdd(string key, Func<string, TValue> factory)
    {
        if (_entries.TryGetValue(key, out var existing)) { return existing; }
        var created = factory(key);
        Set(key, created);
        return created;
    }
}

internal static class PrototypeMath
{
    private const int CurrentReaderRevision = 1;

    public static VectorTag BuildTag(int dimensions)
        => new("venn-local", CurrentReaderRevision, $"aligned-{dimensions}", dimensions, ["text"]);

    public static float[] Normalize(float[] vector)
    {
        var result = (float[])vector.Clone();
        NormalizeInPlace(result);
        return result;
    }

    public static void NormalizeInPlace(Span<float> vector)
    {
        var norm = TensorPrimitives.Norm(vector);
        if (norm > 1e-6f) { TensorPrimitives.Divide(vector, norm, vector); }
    }

    public static VennClassPrototype? ComputeRewardWeightedPrototype(string action, IReadOnlyList<VennPrecedent> precedents, int dimensions)
    {
        var centroidSum = new float[dimensions];
        var totalWeight = 0.0;
        var outcomeSum = 0.0;

        foreach (var p in precedents)
        {
            if (p.Embedding.Length != dimensions) { continue; }
            var rw = (float)Math.Max(0.1, p.OutcomeScore);
            TensorPrimitives.MultiplyAdd(p.Embedding.AsSpan(), rw, centroidSum.AsSpan(), centroidSum.AsSpan());
            totalWeight += rw;
            outcomeSum += p.OutcomeScore;
        }

        if (totalWeight <= 0) { return null; }
        TensorPrimitives.Multiply(centroidSum.AsSpan(), (float)(1.0 / totalWeight), centroidSum.AsSpan());
        NormalizeInPlace(centroidSum);
        return new VennClassPrototype(action, centroidSum, precedents.Count, outcomeSum / precedents.Count);
    }

    public static VennChoiceResult SelectBestPrototypeHit(SimdSlabHit[] hits, string[]? candidateActions, double threshold)
    {
        var allowed = candidateActions is { Length: > 0 } ? candidateActions.ToHashSet(StringComparer.Ordinal) : null;
        var scores = new Dictionary<string, double>(hits.Length, StringComparer.Ordinal);
        string? bestAction = null;
        var bestScore = double.NegativeInfinity;

        foreach (var hit in hits)
        {
            if (allowed is not null && !allowed.Contains(hit.Action)) { continue; }
            var sim = (double)hit.Similarity;
            scores[hit.Action] = sim;
            if (sim > bestScore) { bestScore = sim; bestAction = hit.Action; }
        }

        return bestAction is null || bestScore < threshold
            ? new VennChoiceResult(null, Math.Max(0.0, bestScore), Abstained: true, scores)
            : new VennChoiceResult(bestAction, bestScore, Abstained: false, scores);
    }
}
