using System.Collections.Concurrent;
using System.Numerics.Tensors;
using IntoChat.State;

namespace IntoChat.Modules.AI.Memory;

internal sealed class InMemoryBrainVectorStore : IBrainVectorStore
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
            var aligned = entry.Vector.Length == 0 || entry.Vector.Length == EmbeddingGuard.CanonicalDimensions
                ? entry
                : entry with { Vector = EmbeddingGuard.FitToDimensions(entry.Vector) };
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
        var tokens = TokenizeBilingual(queryText);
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
            var lexical = ScoreLexical(tokens, stored.Entry.Title, stored.Entry.Text);
            if (dense > 0.0 || lexical > 0.0)
            {
                scored.Add((stored, dense, lexical));
            }
        }

        IReadOnlyList<VectorCompassHit> hits = [.. FuseRrf(scored)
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
        if (query.IsEmpty || candidate.Length == 0 || candidate.Length != query.Length) { return 0.0; }
        var sim = TensorPrimitives.CosineSimilarity(query, candidate);
        return !float.IsNaN(sim) && sim > 0f ? sim : 0.0;
    }

    private static VectorCompassHit ToHit(StoredEntry s, double score)
        => new(s.Entry.EntryId, s.Collection, s.Entry.Kind, s.Entry.Title, s.Entry.Text, score, s.Entry.OccurredAtUnixMs, s.Entry.Metadata);

    private static List<string> TokenizeBilingual(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? []
            : [.. text.ToLowerInvariant()
                .Split([' ', '\t', '\r', '\n', ',', '.', ':', ';', '!', '?', '/', '\\', '-', '_', '(', ')', '[', ']', '{', '}', '"', '\''],
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal)];

    private static double ScoreLexical(IReadOnlyList<string> tokens, string title, string text)
    {
        if (tokens.Count == 0) { return 0.0; }
        var hits = 0;
        foreach (var token in tokens)
        {
            if (title.Contains(token, StringComparison.OrdinalIgnoreCase)
                || text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                hits++;
            }
        }

        return (double)hits / tokens.Count;
    }

    private static IEnumerable<(StoredEntry Item, double Score)> FuseRrf(List<(StoredEntry Item, double Dense, double Lexical)> scored)
    {
        const double k = 60.0;
        var denseRanks = scored.Where(static s => s.Dense > 0.0)
            .OrderByDescending(static s => s.Dense)
            .Select((s, i) => (s.Item, Rank: i + 1))
            .ToDictionary(static x => x.Item, static x => x.Rank);
        var lexicalRanks = scored.Where(static s => s.Lexical > 0.0)
            .OrderByDescending(static s => s.Lexical)
            .Select((s, i) => (s.Item, Rank: i + 1))
            .ToDictionary(static x => x.Item, static x => x.Rank);

        foreach (var (item, _, _) in scored)
        {
            var rrf = 0.0;
            if (denseRanks.TryGetValue(item, out var d)) { rrf += 1.0 / (k + d); }
            if (lexicalRanks.TryGetValue(item, out var l)) { rrf += 1.0 / (k + l); }
            yield return (item, rrf);
        }
    }
}
