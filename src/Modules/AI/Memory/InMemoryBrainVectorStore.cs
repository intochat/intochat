using System.Collections.Concurrent;
using System.Numerics.Tensors;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed class InMemoryBrainVectorStore(ProcrustesCompassAligner aligner) : IBrainVectorStore
{
    private readonly ConcurrentDictionary<(string Brain, string Collection, string EntryId), StoredEntry> _entries = new();

    private sealed record StoredEntry(string Brain, string Collection, VectorCompassEntry Entry, bool Inhibited);

    public ValueTask UpsertBatchAsync(
        BrainId brain,
        string collection,
        IReadOnlyList<VectorCompassEntry> entries,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        foreach (var entry in entries)
        {
            var aligned = entry.Vector.Length == 0 || entry.Vector.Length == aligner.TargetDimensions
                ? entry
                : entry with { Vector = aligner.Project(modelId: null, entry.Vector) };
            _entries[(brain.Value, collection, entry.EntryId)] = new StoredEntry(brain.Value, collection, aligned, Inhibited: false);
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<IReadOnlyList<VectorCompassHit>> SearchTopKAsync(
        BrainId brain,
        string? collection,
        ReadOnlyMemory<float> queryVector,
        string? queryText,
        VectorCompassFilter? filter,
        int topK,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var tokens = LocalVectorIndexHelpers.TokenizeBilingual(queryText);
        var limit = Math.Max(1, topK);

        if (tokens.Count == 0 && queryVector.IsEmpty)
        {
            return ValueTask.FromResult(FilterMatches(brain, collection, filter)
                .OrderByDescending(static s => s.Entry.OccurredAtUnixMs)
                .Take(limit)
                .Select(static s => ToHit(s, 1.0))
                .ToArray() as IReadOnlyList<VectorCompassHit>);
        }

        var scored = new List<(StoredEntry Item, double Dense, double Lexical)>();
        foreach (var stored in FilterMatches(brain, collection, filter))
        {
            var dense = ComputeDense(queryVector.Span, stored.Entry.Vector);
            var lexical = LocalVectorIndexHelpers.ScoreLexical(tokens, stored.Entry.Title, stored.Entry.Text);
            if (dense > 0.0 || lexical > 0.0)
            {
                scored.Add((stored, dense, lexical));
            }
        }

        IReadOnlyList<VectorCompassHit> hits = [.. ReciprocalRankFusion.Fuse(scored)
            .OrderByDescending(static r => r.Score)
            .Take(limit)
            .Select(static r => ToHit(r.Item, r.Score))];
        return ValueTask.FromResult(hits);
    }

    public ValueTask InhibitEntryAsync(BrainId brain, string memoryId, long inhibitedAtUnixMs, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        foreach (var (key, stored) in _entries)
        {
            if (!string.Equals(stored.Brain, brain.Value, StringComparison.Ordinal)) { continue; }
            var storedMemId = stored.Entry.Metadata?.GetValueOrDefault("memoryId") ?? stored.Entry.EntryId;
            if (string.Equals(storedMemId, memoryId, StringComparison.Ordinal))
            {
                _entries[key] = stored with { Inhibited = true };
            }
        }

        return ValueTask.CompletedTask;
    }

    private IEnumerable<StoredEntry> FilterMatches(BrainId brain, string? collection, VectorCompassFilter? filter)
        => _entries.Values.Where(s =>
            !s.Inhibited
            && string.Equals(s.Brain, brain.Value, StringComparison.Ordinal)
            && (collection is null || string.Equals(s.Collection, collection, StringComparison.Ordinal))
            && (filter?.Kind is null || string.Equals(s.Entry.Kind, filter.Kind, StringComparison.OrdinalIgnoreCase))
            && (filter?.FromUnixMs is null || s.Entry.OccurredAtUnixMs >= filter.FromUnixMs.Value)
            && (filter?.ToUnixMs is null || s.Entry.OccurredAtUnixMs <= filter.ToUnixMs.Value));

    private static double ComputeDense(ReadOnlySpan<float> query, float[] candidate)
    {
        if (query.IsEmpty || candidate.Length == 0) { return 0.0; }
        var sim = candidate.Length == query.Length
            ? TensorPrimitives.CosineSimilarity(query, candidate)
            : TensorPrimitives.CosineSimilarity(query, ProcrustesCompassAligner.ProjectOrthogonalDeterministic(candidate, query.Length));
        return !float.IsNaN(sim) && sim > 0f ? sim : 0.0;
    }

    private static VectorCompassHit ToHit(StoredEntry s, double score)
        => new(s.Collection, s.Entry.EntryId, s.Entry.Kind, s.Entry.Title, s.Entry.Text, score, s.Entry.OccurredAtUnixMs, s.Entry.Metadata);
}
