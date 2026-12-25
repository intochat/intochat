using System.Collections.Concurrent;
using IntoChat.Modules.RelateDb;
using Microsoft.Extensions.Options;

namespace IntoChat.Memory;

internal sealed class HybridVectorMemoryStore : IMemoryStore
{
    private readonly IRelateGraphs? _relateGraphs;
    private readonly IMemoryEmbedder? _embedder;
    private readonly MemoryOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly HybridMemoryPersistence _persistence;
    private readonly ConcurrentDictionary<(string BrainId, string MemoryId), MemoryItem> _items = new();

    public HybridVectorMemoryStore(
        IRelateGraphs? relateGraphs = null,
        IMemoryEmbedder? embedder = null,
        IOptions<MemoryOptions>? options = null,
        TimeProvider? timeProvider = null)
    {
        _relateGraphs = relateGraphs;
        _embedder = embedder;
        _options = options?.Value ?? new MemoryOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _persistence = new HybridMemoryPersistence(_options.StorageDirectory);
        LoadPersistedItems();
    }

    public async Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ct.ThrowIfCancellationRequested();

        VerbatimGroundingGate.Enforce(item, _options.RequireVerbatimGrounding);

        var id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id;
        var embedding = await EnsureEmbeddingAsync(item, ct);
        var stored = item with { Id = id, Embedding = embedding };
        _items[(stored.BrainId, stored.Id)] = stored;

        await _persistence.SaveSnapshotAsync(_items.Values, ct);
        await TrySyncRelateNodeAsync(stored, ct);
        return stored.Id;
    }

    public async Task<bool> DeleteAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_items.TryRemove((brainId, memoryId), out _))
        {
            return false;
        }

        await _persistence.SaveSnapshotAsync(_items.Values, ct);
        await TryDeleteRelateNodeAsync(brainId, memoryId, ct);
        return true;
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

        var candidates = _items.Values.Where(item => MatchesFilters(item, query)).ToArray();
        var tokens = SplitTokens(query.Text);
        var queryVec = query.QueryEmbedding is { Length: DeterministicMemoryEmbedder.Dimensions } qv ? qv : null;
        var limit = Math.Clamp(query.Limit, 1, 64);

        var ranked = HybridMemoryRanker.Rank(candidates, tokens, queryVec, _timeProvider.GetUtcNow(), limit);
        return Task.FromResult(ranked);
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

    private void LoadPersistedItems()
    {
        foreach (var item in _persistence.LoadSnapshot())
        {
            _items[(item.BrainId, item.Id)] = item;
        }
    }

    private async Task<float[]?> EnsureEmbeddingAsync(MemoryItem item, CancellationToken ct)
    {
        if (item.Embedding is { Length: DeterministicMemoryEmbedder.Dimensions })
        {
            return item.Embedding;
        }

        var text = $"{item.Title}\n{item.Content}";
        if (_embedder is not null)
        {
            var vec = await _embedder.EmbedAsync(text, ct);
            if (vec.Length == DeterministicMemoryEmbedder.Dimensions) { return vec; }
        }

        return DeterministicMemoryEmbedder.Embed(text);
    }

    private async Task TrySyncRelateNodeAsync(MemoryItem item, CancellationToken ct)
    {
        if (_relateGraphs is null || string.IsNullOrWhiteSpace(item.BrainId)) { return; }
        var graph = _relateGraphs.For(new BrainId(item.BrainId));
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

    private async Task TryDeleteRelateNodeAsync(string brainId, string memoryId, CancellationToken ct)
    {
        if (_relateGraphs is null || string.IsNullOrWhiteSpace(brainId)) { return; }
        var graph = _relateGraphs.For(new BrainId(brainId));
        if (!graph.IsAvailable) { return; }

        await graph.QueryAsync(
            "MATCH (n:MemoryItem {memoryId: $memoryId}) DETACH DELETE n",
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["memoryId"] = memoryId },
            ct);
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

    private static bool IsScopeAllowed(string scopeId, string[] allowedScopes)
        => allowedScopes.Length == 0 || allowedScopes.Contains(scopeId, StringComparer.OrdinalIgnoreCase);

    private static string[] SplitTokens(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
