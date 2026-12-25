using System.Collections.Concurrent;
using IntoChat.RelateDb;
using Microsoft.Extensions.Options;

namespace IntoChat.Memory;

internal sealed class HybridVectorMemoryStore : IMemoryStore
{
    private readonly IMemoryEmbedder? _embedder;
    private readonly QdrantMemoryVectorIndex? _qdrantIndex;
    private readonly ZettelkastenGraphStore _graphStore;
    private readonly MemoryOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly HybridMemoryPersistence _persistence;
    private readonly ConcurrentDictionary<(string BrainId, string MemoryId), MemoryItem> _items = new();

    public HybridVectorMemoryStore(
        IRelateGraphs? relateGraphs = null,
        IMemoryEmbedder? embedder = null,
        IOptions<MemoryOptions>? options = null,
        TimeProvider? timeProvider = null,
        QdrantMemoryVectorIndex? qdrantIndex = null,
        ZettelkastenGraphStore? graphStore = null)
    {
        _embedder = embedder;
        _options = options?.Value ?? new MemoryOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _qdrantIndex = qdrantIndex ?? (string.IsNullOrWhiteSpace(_options.QdrantEndpoint) ? null : new QdrantMemoryVectorIndex(options));
        _graphStore = graphStore ?? new ZettelkastenGraphStore(relateGraphs, options);
        _persistence = new HybridMemoryPersistence(_options.StorageDirectory);
        LoadPersistedItems();
    }

    internal ZettelkastenGraphStore GraphStore => _graphStore;

    public async Task<string> UpsertAsync(MemoryItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        ct.ThrowIfCancellationRequested();

        VerbatimGroundingGate.Enforce(item, _options.RequireVerbatimGrounding);

        var id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id;
        var embedding = await EnsureEmbeddingAsync(item, ct);
        var stored = item with { Id = id, Embedding = embedding };
        _items[(stored.BrainId, stored.Id)] = stored;

        await _persistence.UpsertItemAsync(stored, ct);

        var brainItems = _items.Values
            .Where(i => string.Equals(i.BrainId, stored.BrainId, StringComparison.Ordinal))
            .ToArray();
        var superseded = await _graphStore.IndexAsync(stored, brainItems, ct);

        if (_qdrantIndex is { IsEnabled: true } && embedding is not null)
        {
            _ = await _qdrantIndex.UpsertPointerAsync(stored.BrainId, stored.Id, stored.ScopeId, stored.Kind, active: true, embedding, ct);
            foreach (var oldId in superseded)
            {
                if (_items.TryGetValue((stored.BrainId, oldId), out var oldItem) && oldItem.Embedding is not null)
                {
                    _ = await _qdrantIndex.UpsertPointerAsync(oldItem.BrainId, oldItem.Id, oldItem.ScopeId, oldItem.Kind, active: false, oldItem.Embedding, ct);
                }
            }
        }

        return stored.Id;
    }

    public async Task<bool> DeleteAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_items.TryRemove((brainId, memoryId), out _))
        {
            return false;
        }

        await _persistence.DeleteItemAsync(brainId, memoryId, ct);
        await _graphStore.DeleteAsync(brainId, memoryId, ct);
        if (_qdrantIndex is { IsEnabled: true })
        {
            _ = await _qdrantIndex.DeletePointerAsync(brainId, memoryId, ct);
        }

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

    public async Task<MemorySearchResult[]> SearchAsync(MemorySearchQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();

        var candidates = _items.Values.Where(item => MatchesFilters(item, query)).ToArray();
        var tokens = SplitTokens(query.Text);
        var queryVec = query.QueryEmbedding is { Length: DeterministicMemoryEmbedder.Dimensions } qv ? qv : null;
        var limit = Math.Clamp(query.Limit, 1, 64);

        Dictionary<string, double>? qdrantScores = null;
        if (_qdrantIndex is { IsEnabled: true } && queryVec is not null)
        {
            var hits = await _qdrantIndex.SearchPointersAsync(query.BrainId, query.AllowedScopes, queryVec, limit * 2, includeInactive: false, ct);
            if (hits.Length > 0)
            {
                qdrantScores = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var hit in hits)
                {
                    qdrantScores[hit.MemoryId] = hit.Score;
                }
            }
        }

        var seedIds = CollectSeedIds(query.BrainId, candidates, tokens, qdrantScores);
        Dictionary<string, double>? graphNeighborScores = null;
        if (seedIds.Count > 0)
        {
            var neighbors = _graphStore.TraverseNeighbors(query.BrainId, seedIds, maxHops: 2, limit: limit * 2);
            if (neighbors.Length > 0)
            {
                graphNeighborScores = new Dictionary<string, double>(StringComparer.Ordinal);
                foreach (var n in neighbors)
                {
                    graphNeighborScores[n.MemoryId] = n.Weight;
                }
            }
        }

        return HybridMemoryRanker.Rank(
            candidates,
            tokens,
            queryVec,
            _timeProvider.GetUtcNow(),
            limit,
            isActive: id => _graphStore.IsActive(query.BrainId, id),
            qdrantScores: qdrantScores,
            graphNeighborScores: graphNeighborScores);
    }

    public Task<MemoryItem[]> ListByKindAsync(
        string brainId, string[] allowedScopes, MemoryKind kind, int limit = 32, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var results = _items.Values
            .Where(i => string.Equals(i.BrainId, brainId, StringComparison.Ordinal)
                && i.Kind == kind
                && IsScopeAllowed(i.ScopeId, allowedScopes)
                && _graphStore.IsActive(brainId, i.Id))
            .OrderByDescending(static i => i.Importance)
            .ThenByDescending(static i => i.OccurredAt)
            .Take(Math.Clamp(limit, 1, 128))
            .ToArray();

        return Task.FromResult(results);
    }

    private void LoadPersistedItems()
    {
        foreach (var item in _persistence.LoadAll())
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

    private List<string> CollectSeedIds(
        string brainId,
        MemoryItem[] candidates,
        string[] tokens,
        Dictionary<string, double>? qdrantScores)
    {
        var seeds = new HashSet<string>(StringComparer.Ordinal);
        if (qdrantScores is not null) { foreach (var id in qdrantScores.Keys) { seeds.Add(id); } }
        if (tokens.Length > 0)
        {
            foreach (var ftsId in _persistence.SearchFtsIds(brainId, tokens, 16)) { seeds.Add(ftsId); }
            foreach (var item in candidates)
            {
                if (tokens.Any(t => item.Title.Contains(t, StringComparison.OrdinalIgnoreCase)
                        || item.Content.Contains(t, StringComparison.OrdinalIgnoreCase)))
                {
                    seeds.Add(item.Id);
                }
            }
        }

        return seeds.Take(16).ToList();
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
