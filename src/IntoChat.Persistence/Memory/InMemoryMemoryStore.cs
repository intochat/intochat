using System.Collections.Concurrent;
using System.Numerics.Tensors;
using IntoChat.Memory;

namespace IntoChat.Persistence.Memory;

public sealed class InMemoryMemoryStore : IMemoryStore
{
    private readonly ConcurrentDictionary<(string BrainId, string Id), MemoryItem> _items = new();

    public Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(item);
        _items[(item.BrainId, item.Id)] = item;
        return Task.FromResult(item.Id);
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

        return Task.FromResult(IsScopeAllowed(item.ScopeId, allowedScopes) ? item : null);
    }

    public Task<MemorySearchResult[]> SearchAsync(MemorySearchQuery query, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(query);
        var limit = Math.Clamp(query.Limit, 1, 64);
        var terms = Tokenize(query.Text);
        var person = string.IsNullOrWhiteSpace(query.Person) ? null : query.Person.Trim();

        var scored = new List<MemorySearchResult>();
        foreach (var item in _items.Values)
        {
            if (!MatchesFilter(item, query, person))
            {
                continue;
            }

            var score = ScoreItem(item, terms, query.QueryEmbedding);
            if (score > 0 || (terms.Length == 0 && query.QueryEmbedding is null))
            {
                scored.Add(new MemorySearchResult(item, score));
            }
        }

        return Task.FromResult(scored
            .OrderByDescending(static r => r.Score)
            .ThenByDescending(static r => r.Item.Importance)
            .ThenByDescending(static r => r.Item.OccurredAt)
            .Take(limit)
            .ToArray());
    }

    public Task<MemoryItem[]> ListByKindAsync(string brainId, string[] allowedScopes, MemoryKind kind, int limit = 32, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var bounded = Math.Clamp(limit, 1, 128);
        return Task.FromResult(_items.Values
            .Where(i => string.Equals(i.BrainId, brainId, StringComparison.Ordinal)
                && i.Kind == kind
                && IsScopeAllowed(i.ScopeId, allowedScopes))
            .OrderByDescending(static i => i.Importance)
            .ThenByDescending(static i => i.OccurredAt)
            .Take(bounded)
            .ToArray());
    }

    private static bool MatchesFilter(MemoryItem item, MemorySearchQuery query, string? person)
    {
        if (!string.Equals(item.BrainId, query.BrainId, StringComparison.Ordinal)) { return false; }
        if (!IsScopeAllowed(item.ScopeId, query.AllowedScopes)) { return false; }
        if (query.FromUtc is { } from && item.OccurredAt < from) { return false; }
        if (query.ToUtc is { } to && item.OccurredAt > to) { return false; }
        if (person is not null
            && !item.Title.Contains(person, StringComparison.OrdinalIgnoreCase)
            && !item.Content.Contains(person, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static bool IsScopeAllowed(string scopeId, string[] allowedScopes)
        => allowedScopes.Length == 0
            || allowedScopes.Contains(scopeId, StringComparer.OrdinalIgnoreCase);

    private static double ScoreItem(MemoryItem item, string[] terms, float[]? queryEmbedding)
    {
        var lexical = ComputeLexicalScore(item, terms);
        var semantic = ComputeSemanticScore(item.Embedding, queryEmbedding);
        var importanceBoost = Math.Clamp(item.Importance, 1, 10) * 0.01;
        return (semantic * 0.65) + (lexical * 0.35) + importanceBoost;
    }

    private static double ComputeLexicalScore(MemoryItem item, string[] terms)
    {
        if (terms.Length == 0) { return 0.1; }
        var hits = 0;
        foreach (var term in terms)
        {
            if (item.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || item.Content.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                hits++;
            }
        }

        return (double)hits / terms.Length;
    }

    private static double ComputeSemanticScore(float[]? a, float[]? b)
    {
        if (a is null || b is null || a.Length == 0 || a.Length != b.Length) { return 0; }
        var similarity = TensorPrimitives.CosineSimilarity(a, b);
        return float.IsFinite(similarity) ? Math.Max(0, similarity) : 0;
    }

    private static string[] Tokenize(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split([' ', '\t', '\r', '\n', ',', '.', ':', ';', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
