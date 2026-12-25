using System.Collections.Concurrent;
using System.Numerics.Tensors;
using IntoChat.Modules.RelateDb;

namespace IntoChat.Memory;

internal sealed class HybridVectorMemoryStore(
    IRelateGraphs? relateGraphs = null,
    IMemoryEmbedder? embedder = null) : IMemoryStore
{
    private const double VectorWeight = 0.60;
    private const double LexicalWeight = 0.40;
    private const double PureCosineThreshold = 0.35;

    private readonly ConcurrentDictionary<(string BrainId, string MemoryId), MemoryItem> _items = new();

    public async Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ct.ThrowIfCancellationRequested();

        var id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id;
        var embedding = await EnsureEmbeddingAsync(item, ct);
        var stored = item with { Id = id, Embedding = embedding };
        _items[(stored.BrainId, stored.Id)] = stored;

        await TrySyncRelateNodeAsync(stored, ct);
        return stored.Id;
    }

    public Task<bool> DeleteAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_items.TryRemove((brainId, memoryId), out _));
    }

    public Task<MemoryItem?> GetAsync(string brainId, string memoryId, string[] allowedScopes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_items.TryGetValue((brainId, memoryId), out var item))
        {
            return Task.FromResult<MemoryItem?>(null);
        }

        return IsScopeAllowed(item.ScopeId, allowedScopes)
            ? Task.FromResult<MemoryItem?>(item)
            : Task.FromResult<MemoryItem?>(null);
    }

    public Task<MemorySearchResult[]> SearchAsync(MemorySearchQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();

        var tokens = SplitTokens(query.Text);
        var queryVec = query.QueryEmbedding is { Length: DeterministicMemoryEmbedder.Dimensions } qv ? qv : null;
        var matches = new List<MemorySearchResult>();

        foreach (var item in _items.Values)
        {
            if (!MatchesFilters(item, query)) { continue; }
            if (TryScore(item, tokens, queryVec, out var score))
            {
                matches.Add(new MemorySearchResult(item, score));
            }
        }

        var ordered = matches
            .OrderByDescending(static m => m.Score)
            .ThenByDescending(static m => m.Item.Importance)
            .ThenByDescending(static m => m.Item.OccurredAt)
            .Take(Math.Clamp(query.Limit, 1, 64))
            .ToArray();

        return Task.FromResult(ordered);
    }

    public Task<MemoryItem[]> ListByKindAsync(
        string brainId, string[] allowedScopes, MemoryKind kind, int limit = 32, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var results = _items.Values
            .Where(i => string.Equals(i.BrainId, brainId, StringComparison.Ordinal)
                && i.Kind == kind
                && IsScopeAllowed(i.ScopeId, allowedScopes))
            .OrderByDescending(static i => i.Importance)
            .ThenByDescending(static i => i.OccurredAt)
            .Take(Math.Clamp(limit, 1, 128))
            .ToArray();

        return Task.FromResult(results);
    }

    private async Task<float[]?> EnsureEmbeddingAsync(MemoryItem item, CancellationToken ct)
    {
        if (item.Embedding is { Length: DeterministicMemoryEmbedder.Dimensions })
        {
            return item.Embedding;
        }

        var text = $"{item.Title}\n{item.Content}";
        if (embedder is not null)
        {
            var vec = await embedder.EmbedAsync(text, ct);
            if (vec.Length == DeterministicMemoryEmbedder.Dimensions) { return vec; }
        }

        return DeterministicMemoryEmbedder.Embed(text);
    }

    private async Task TrySyncRelateNodeAsync(MemoryItem item, CancellationToken ct)
    {
        if (relateGraphs is null || string.IsNullOrWhiteSpace(item.BrainId)) { return; }
        var graph = relateGraphs.For(new BrainId(item.BrainId));
        if (!graph.IsAvailable) { return; }

        var props = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["scopeId"] = item.ScopeId,
            ["kind"] = item.Kind.ToString(),
            ["title"] = item.Title,
            ["importance"] = item.Importance,
        };
        _ = await graph.UpsertNodeAsync("MemoryItem", "memoryId", item.Id, props, ct);
    }

    private static bool MatchesFilters(MemoryItem item, MemorySearchQuery query)
    {
        if (!string.Equals(item.BrainId, query.BrainId, StringComparison.Ordinal)) { return false; }
        if (!IsScopeAllowed(item.ScopeId, query.AllowedScopes)) { return false; }
        if (query.FromUtc is { } from && item.OccurredAt < from) { return false; }
        if (query.ToUtc is { } to && item.OccurredAt > to) { return false; }
        if (!string.IsNullOrWhiteSpace(query.Person)
            && !item.Title.Contains(query.Person, StringComparison.OrdinalIgnoreCase)
            && !item.Content.Contains(query.Person, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static bool TryScore(MemoryItem item, string[] tokens, float[]? queryVec, out double score)
    {
        if (tokens.Length == 0 && queryVec is null)
        {
            score = 1.0;
            return true;
        }

        var lexical = ComputeLexicalScore(item, tokens);
        var hasVector = queryVec is not null && item.Embedding is { Length: DeterministicMemoryEmbedder.Dimensions };
        if (hasVector)
        {
            var cosine = Math.Clamp((double)TensorPrimitives.CosineSimilarity(queryVec!, item.Embedding!), 0.0, 1.0);
            if (tokens.Length == 0)
            {
                score = cosine;
                return cosine >= PureCosineThreshold;
            }

            if (lexical <= 0.0 && cosine < PureCosineThreshold)
            {
                score = 0.0;
                return false;
            }

            score = (VectorWeight * cosine) + (LexicalWeight * lexical);
            return true;
        }

        score = lexical;
        return lexical > 0.0;
    }

    private static double ComputeLexicalScore(MemoryItem item, string[] tokens)
    {
        if (tokens.Length == 0) { return 0.0; }
        var hits = 0;
        foreach (var token in tokens)
        {
            if (item.Title.Contains(token, StringComparison.OrdinalIgnoreCase)
                || item.Content.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                hits++;
            }
        }

        return (double)hits / tokens.Length;
    }

    private static bool IsScopeAllowed(string scopeId, string[] allowedScopes)
        => allowedScopes.Length == 0 || allowedScopes.Contains(scopeId, StringComparer.OrdinalIgnoreCase);

    private static string[] SplitTokens(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
