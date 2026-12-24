using System.Collections.Concurrent;

namespace IntoChat.Memory;

internal sealed class InMemoryMemoryStore : IMemoryStore
{
    private readonly ConcurrentDictionary<(string BrainId, string MemoryId), MemoryItem> _items = new();

    public Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ct.ThrowIfCancellationRequested();
        var id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id;
        var stored = item with { Id = id };
        _items[(stored.BrainId, stored.Id)] = stored;
        return Task.FromResult(stored.Id);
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

        if (allowedScopes.Length > 0 && !allowedScopes.Contains(item.ScopeId, StringComparer.OrdinalIgnoreCase))
        {
            return Task.FromResult<MemoryItem?>(null);
        }

        return Task.FromResult<MemoryItem?>(item);
    }

    public Task<MemorySearchResult[]> SearchAsync(MemorySearchQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();
        var tokens = string.IsNullOrWhiteSpace(query.Text)
            ? []
            : query.Text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var matches = new List<MemorySearchResult>();
        foreach (var item in _items.Values)
        {
            if (!string.Equals(item.BrainId, query.BrainId, StringComparison.Ordinal)) { continue; }
            if (query.AllowedScopes.Length > 0 && !query.AllowedScopes.Contains(item.ScopeId, StringComparer.OrdinalIgnoreCase)) { continue; }
            if (query.FromUtc is { } from && item.OccurredAt < from) { continue; }
            if (query.ToUtc is { } to && item.OccurredAt > to) { continue; }
            if (!string.IsNullOrWhiteSpace(query.Person)
                && !item.Title.Contains(query.Person, StringComparison.OrdinalIgnoreCase)
                && !item.Content.Contains(query.Person, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            double score;
            if (tokens.Length == 0)
            {
                score = 1.0;
            }
            else
            {
                var hits = 0;
                foreach (var token in tokens)
                {
                    if (item.Title.Contains(token, StringComparison.OrdinalIgnoreCase)
                        || item.Content.Contains(token, StringComparison.OrdinalIgnoreCase))
                    {
                        hits++;
                    }
                }

                if (hits == 0) { continue; }
                score = (double)hits / tokens.Length;
            }

            matches.Add(new MemorySearchResult(item, score));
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
                && (allowedScopes.Length == 0 || allowedScopes.Contains(i.ScopeId, StringComparer.OrdinalIgnoreCase)))
            .OrderByDescending(static i => i.Importance)
            .ThenByDescending(static i => i.OccurredAt)
            .Take(Math.Clamp(limit, 1, 128))
            .ToArray();

        return Task.FromResult(results);
    }
}
