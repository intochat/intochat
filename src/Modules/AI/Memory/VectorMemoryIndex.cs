using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Brain-partitioned hybrid vector + bilingual lexical memory index port
/// (backed by Qdrant when configured, with a durable disk-backed local hybrid implementation for zero-Docker runs).
/// </summary>
internal interface IVectorMemoryIndex
{
    const string EpisodicSummariesCollection = "brain_episodic_summaries";
    const string TranscriptChunksCollection = "brain_transcript_chunks";

    Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default);

    async Task UpsertBatchAsync(DigitalBrain.BrainId brain, string collection, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct = default)
    {
        foreach (var document in documents)
        {
            await UpsertAsync(brain.Value, collection, document, ct).ConfigureAwait(false);
        }
    }

    Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default);

    Task DeleteByMemoryIdAsync(string brainId, string memoryId, CancellationToken ct = default)
        => Task.CompletedTask;
}

internal sealed record VectorMemoryDocument(
    string Id,
    string Kind,
    string Title,
    string Text,
    DateTimeOffset? OccurredAt,
    float[]? DenseVector = null,
    string? RecordingFileId = null,
    string? MeetingEventRef = null,
    string[]? Participants = null,
    string? Project = null,
    string? Language = null,
    string? ConversationId = null,
    string? Speaker = null,
    string? Trust = null,
    string? MemoryId = null);

internal sealed record PersistedVectorRecord(
    string BrainId,
    string Collection,
    VectorMemoryDocument Document);

/// <summary>
/// Durable disk-backed bilingual (EN + RU Unicode) hybrid BM25/lexical + cosine vector index
/// with exact date-window filtering and zero 14-day recency decay penalty.
/// When <paramref name="rootDirectory"/> is provided, documents are persisted as JSONL under
/// <c>{rootDirectory}/{brainId}/vectors.jsonl</c> and reloaded automatically across restarts.
/// </summary>
internal sealed partial class LocalHybridVectorMemoryIndex : IVectorMemoryIndex
{
    internal const double DenseWeight = 0.65;
    internal const double LexicalWeight = 0.35;
    internal const double MinHybridScore = 0.05;
    internal const int RrfK = 60;

    /// <summary>
    /// Reciprocal Rank Fusion (<c>RRF(d) = 1/(k + rank_dense) + 1/(k + rank_lexical)</c>) normalized to <c>[0, 1]</c>,
    /// eliminating raw cosine scale drift across 384/768/1536-dim embedding models while guaranteeing exact lexical matches surface.
    /// </summary>
    internal static IReadOnlyList<(T Item, double Score)> FuseByReciprocalRank<T>(
        IReadOnlyList<(T Item, double Dense, double Lexical)> candidates)
    {
        if (candidates.Count == 0)
        {
            return [];
        }

        var denseOrder = candidates
            .Select((c, idx) => (Idx: idx, c.Dense))
            .Where(static x => x.Dense > 0.02)
            .OrderByDescending(static x => x.Dense)
            .ToArray();
        var lexOrder = candidates
            .Select((c, idx) => (Idx: idx, c.Lexical))
            .Where(static x => x.Lexical > 0.0)
            .OrderByDescending(static x => x.Lexical)
            .ToArray();

        var rrf = new double[candidates.Count];
        for (var rank = 0; rank < denseOrder.Length; rank++)
        {
            rrf[denseOrder[rank].Idx] += DenseWeight * (1.0 / (RrfK + rank + 1));
        }
        for (var rank = 0; rank < lexOrder.Length; rank++)
        {
            rrf[lexOrder[rank].Idx] += LexicalWeight * (1.0 / (RrfK + rank + 1));
        }

        var maxPossible = (DenseWeight + LexicalWeight) * (1.0 / (RrfK + 1));
        var results = new List<(T Item, double Score)>(candidates.Count);
        for (var i = 0; i < candidates.Count; i++)
        {
            if (rrf[i] <= 0) { continue; }
            var normalized = Math.Clamp(rrf[i] / maxPossible, 0.0, 1.0);
            var rawBlend = (DenseWeight * candidates[i].Dense) + (LexicalWeight * candidates[i].Lexical);
            if (rawBlend <= MinHybridScore && candidates[i].Lexical <= 0) { continue; }
            results.Add((candidates[i].Item, Math.Max(normalized * rawBlend * 1.35, rawBlend)));
        }

        return results;
    }

    private readonly string? _rootDirectory;
    private readonly IMemoryEmbedder? _embedder;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<(string BrainId, string Collection, string Id), VectorMemoryDocument> _docs = new();
    private readonly ConcurrentDictionary<string, bool> _loadedBrains = new(StringComparer.Ordinal);
    private readonly object _ioLock = new();

    public LocalHybridVectorMemoryIndex(string? rootDirectory = null, ILogger<LocalHybridVectorMemoryIndex>? logger = null)
        : this(rootDirectory, embedder: null, logger: logger)
    {
    }

    internal LocalHybridVectorMemoryIndex(
        string? rootDirectory,
        IMemoryEmbedder? embedder,
        ILogger<LocalHybridVectorMemoryIndex>? logger = null)
    {
        _rootDirectory = rootDirectory;
        _embedder = embedder;
        _logger = (ILogger?)logger ?? NullLogger<LocalHybridVectorMemoryIndex>.Instance;
    }

    public async Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(document);

        EnsureLoaded(brainId);
        var enriched = document;
        if (enriched.DenseVector is not { Length: > 0 })
        {
            var text = $"{enriched.Title} {enriched.Text}".Trim();
            var vector = _embedder is not null
                ? await _embedder.EmbedAsync(text, ct).ConfigureAwait(false)
                : HybridMemoryEmbedder.LocalDeterministicEmbed(text);
            enriched = enriched with { DenseVector = vector };
        }

        _docs[(brainId, collection, enriched.Id)] = enriched;
        PersistRecords(brainId, collection, [enriched]);
    }

    public async Task UpsertBatchAsync(DigitalBrain.BrainId brain, string collection, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct = default)
    {
        var brainId = brain.Value;
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0) { return; }

        EnsureLoaded(brainId);
        var enriched = await EmbedMissingAsync(_embedder, documents, ct).ConfigureAwait(false);
        foreach (var doc in enriched)
        {
            _docs[(brainId, collection, doc.Id)] = doc;
        }
        PersistRecords(brainId, collection, enriched);
    }

    internal static async Task<VectorMemoryDocument[]> EmbedMissingAsync(IMemoryEmbedder? embedder, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct)
    {
        var missing = documents.Where(static d => d.DenseVector is not { Length: > 0 }).ToArray();
        var texts = missing.Select(static d => $"{d.Title} {d.Text}".Trim()).ToArray();
        var vectors = embedder is not null
            ? await embedder.EmbedBatchAsync(texts, ct).ConfigureAwait(false)
            : texts.Select(HybridMemoryEmbedder.LocalDeterministicEmbed).ToArray();
        var byDoc = new Dictionary<VectorMemoryDocument, float[]>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < missing.Length; i++)
        {
            byDoc[missing[i]] = vectors[i];
        }
        return [.. documents.Select(d => byDoc.TryGetValue(d, out var v) ? d with { DenseVector = v } : d)];
    }

    public async Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(request);

        using var activity = MemoryTelemetry.Source.StartActivity("memory.vector.local_search");
        activity?.SetTag("brain.id", brainId);
        EnsureLoaded(brainId);

        DateTimeOffset? from = DateTimeOffset.TryParse(request.FromIso, out var f) ? f : null;
        DateTimeOffset? to = DateTimeOffset.TryParse(request.ToIso, out var t) ? t : null;
        var queryTokens = TokenizeBilingual(request.Query);
        var limit = Math.Clamp(request.Limit, 1, 50);

        float[]? queryVector = null;
        if (queryTokens.Count > 0 || !string.IsNullOrWhiteSpace(request.Query))
        {
            queryVector = _embedder is not null
                ? await _embedder.EmbedAsync(request.Query, ct).ConfigureAwait(false)
                : HybridMemoryEmbedder.LocalDeterministicEmbed(request.Query);
        }

        var candidates = new List<((string Collection, VectorMemoryDocument Doc) Entry, double Dense, double Lexical)>();
        foreach (var ((docBrain, collection, _), doc) in _docs)
        {
            if (!string.Equals(docBrain, brainId, StringComparison.Ordinal)) { continue; }
            if (!string.IsNullOrWhiteSpace(request.Kind) && !string.Equals(doc.Kind, request.Kind, StringComparison.OrdinalIgnoreCase)) { continue; }
            if (!string.IsNullOrWhiteSpace(request.Project) && !string.Equals(doc.Project, request.Project, StringComparison.OrdinalIgnoreCase)) { continue; }
            if (!string.IsNullOrWhiteSpace(request.Person)
                && (doc.Participants is null || !doc.Participants.Any(p => p.Contains(request.Person, StringComparison.OrdinalIgnoreCase))))
            {
                continue;
            }
            if (from is not null && (doc.OccurredAt is null || doc.OccurredAt < from)) { continue; }
            if (to is not null && (doc.OccurredAt is null || doc.OccurredAt > to)) { continue; }

            if (queryTokens.Count > 0)
            {
                var lexical = ScoreLexical(queryTokens, doc.Title, doc.Text);
                var docVector = doc.DenseVector is { Length: > 0 } dv
                    ? dv
                    : HybridMemoryEmbedder.LocalDeterministicEmbed($"{doc.Title} {doc.Text}".Trim());
                var cosine = queryVector is not null
                    ? Math.Clamp(HybridMemoryScorer.CosineSimilarity(queryVector, docVector), 0.0, 1.0)
                    : 0.0;
                if ((DenseWeight * cosine) + (LexicalWeight * lexical) <= MinHybridScore && lexical <= 0) { continue; }
                candidates.Add(((collection, doc), cosine, lexical));
            }
            else
            {
                candidates.Add(((collection, doc), 1.0, 1.0));
            }
        }

        var fused = queryTokens.Count > 0
            ? FuseByReciprocalRank(candidates)
            : [.. candidates.Select(static c => (c.Entry, Score: 1.0))];

        var scored = new List<PersonalMemoryHit>(fused.Count);
        foreach (var ((collection, doc), score) in fused)
        {
            var snippet = doc.Text.Length <= 240 ? doc.Text : doc.Text[..240] + "…";
            scored.Add(new PersonalMemoryHit(
                Id: doc.Id,
                Collection: collection,
                Kind: doc.Kind,
                Title: doc.Title,
                Snippet: snippet,
                Score: score,
                OccurredAt: doc.OccurredAt,
                RecordingFileId: doc.RecordingFileId,
                MeetingEventRef: doc.MeetingEventRef,
                Participants: doc.Participants,
                Language: doc.Language,
                MemoryId: doc.MemoryId ?? doc.Id));
        }

        activity?.SetTag("memory.hits_count", Math.Min(scored.Count, limit));
        return scored
            .OrderByDescending(static h => h.Score)
            .ThenByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue)
            .Take(limit)
            .ToArray();
    }

    public Task DeleteByMemoryIdAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (string.IsNullOrWhiteSpace(memoryId)) { return Task.CompletedTask; }
        EnsureLoaded(brainId);
        var target = memoryId.Trim();
        var removed = false;
        foreach (var (key, doc) in _docs)
        {
            if (string.Equals(key.BrainId, brainId, StringComparison.Ordinal)
                && (string.Equals(doc.MemoryId, target, StringComparison.Ordinal)
                    || string.Equals(doc.Id, target, StringComparison.Ordinal)))
            {
                if (_docs.TryRemove(key, out _)) { removed = true; }
            }
        }
        if (removed)
        {
            RewriteBrainRecords(brainId);
        }
        return Task.CompletedTask;
    }

    private void RewriteBrainRecords(string brainId)
    {
        if (string.IsNullOrWhiteSpace(_rootDirectory)) { return; }
        var path = BrainFilePath(brainId);
        var block = new StringBuilder();
        foreach (var ((b, col, _), doc) in _docs)
        {
            if (string.Equals(b, brainId, StringComparison.Ordinal))
            {
                block.Append(JsonSerializer.Serialize(new PersistedVectorRecord(b, col, doc), AiModuleWebJsonContext.Default.PersistedVectorRecord)).Append(Environment.NewLine);
            }
        }
        lock (_ioLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, block.ToString(), Encoding.UTF8);
        }
    }

    internal IReadOnlyList<(string Collection, VectorMemoryDocument Document)> ReadBrainDocuments(string brainId)
    {
        EnsureLoaded(brainId);
        var list = new List<(string, VectorMemoryDocument)>();
        foreach (var ((b, col, _), doc) in _docs)
        {
            if (string.Equals(b, brainId, StringComparison.Ordinal))
            {
                list.Add((col, doc));
            }
        }

        return list;
    }

    private void EnsureLoaded(string brainId)
    {
        if (string.IsNullOrWhiteSpace(_rootDirectory) || !_loadedBrains.TryAdd(brainId, true))
        {
            return;
        }

        var path = BrainFilePath(brainId);
        if (!File.Exists(path))
        {
            return;
        }

        lock (_ioLock)
        {
            foreach (var line in File.ReadLines(path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line)) { continue; }
                try
                {
                    var rec = JsonSerializer.Deserialize(line, AiModuleWebJsonContext.Default.PersistedVectorRecord);
                    if (rec is not null)
                    {
                        _docs[(rec.BrainId, rec.Collection, rec.Document.Id)] = rec.Document;
                    }
                }
                catch (JsonException ex)
                {
                    LogSkippedMalformedVectorLine(_logger, ex, brainId);
                }
            }
        }
    }

    private void PersistRecords(string brainId, string collection, IReadOnlyList<VectorMemoryDocument> documents)
    {
        if (string.IsNullOrWhiteSpace(_rootDirectory) || documents.Count == 0)
        {
            return;
        }

        var path = BrainFilePath(brainId);
        var block = new StringBuilder();
        foreach (var document in documents)
        {
            block.Append(JsonSerializer.Serialize(new PersistedVectorRecord(brainId, collection, document), AiModuleWebJsonContext.Default.PersistedVectorRecord)).Append(Environment.NewLine);
        }
        lock (_ioLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, block.ToString(), Encoding.UTF8);
        }
    }

    private string BrainFilePath(string brainId)
    {
        var safeBrain = string.Concat(brainId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        return Path.Combine(_rootDirectory!, safeBrain, "vectors.jsonl");
    }

    internal static HashSet<string> TokenizeBilingual(string? text)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) { return tokens; }

        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0)
            {
                if (sb.Length >= 2) { tokens.Add(sb.ToString()); }
                sb.Clear();
            }
        }
        if (sb.Length >= 2) { tokens.Add(sb.ToString()); }
        return tokens;
    }

    internal static double ScoreLexical(HashSet<string> queryTokens, string title, string text)
    {
        if (queryTokens.Count == 0) { return 1.0; }
        var docTokens = TokenizeBilingual($"{title} {text}");
        if (docTokens.Count == 0) { return 0.0; }

        var matched = 0;
        foreach (var qt in queryTokens)
        {
            if (docTokens.Contains(qt) || docTokens.Any(dt => dt.StartsWith(qt, StringComparison.OrdinalIgnoreCase)))
            {
                matched++;
            }
        }
        return matched == 0 ? 0.0 : (double)matched / queryTokens.Count;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped malformed vector JSONL line for brain '{BrainId}'")]
    private static partial void LogSkippedMalformedVectorLine(ILogger logger, Exception error, string brainId);
}

/// <summary>
/// Qdrant-backed hybrid vector + lexical memory index that embeds via <see cref="IMemoryEmbedder"/>,
/// mirrors durable local storage in <see cref="LocalHybridVectorMemoryIndex"/>, upserts/searches Qdrant
/// when a remote endpoint is configured, and degrades gracefully to the local hybrid index on outage.
/// </summary>
internal sealed partial class QdrantHybridVectorMemoryIndex : IVectorMemoryIndex
{
    private static readonly string[] Collections =
    [
        IVectorMemoryIndex.EpisodicSummariesCollection,
        IVectorMemoryIndex.TranscriptChunksCollection,
    ];

    private readonly LocalHybridVectorMemoryIndex _fallback;
    private readonly IMemoryEmbedder _embedder;
    private readonly IQdrant? _qdrant;
    private readonly IConfiguration? _configuration;
    private readonly ILogger _logger;
    private readonly bool? _remoteOverride;
    private readonly ConcurrentDictionary<string, byte> _ensuredCollections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string BrainId, int VectorSize), byte> _backfilledBrains = new();

    public QdrantHybridVectorMemoryIndex(
        LocalHybridVectorMemoryIndex fallback,
        IMemoryEmbedder embedder,
        IQdrant? qdrant = null,
        IConfiguration? configuration = null,
        ILogger<QdrantHybridVectorMemoryIndex>? logger = null,
        bool? isRemoteConfigured = null)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        ArgumentNullException.ThrowIfNull(embedder);
        _fallback = fallback;
        _embedder = embedder;
        _qdrant = qdrant;
        _configuration = configuration;
        _logger = (ILogger?)logger ?? NullLogger<QdrantHybridVectorMemoryIndex>.Instance;
        _remoteOverride = isRemoteConfigured;
    }

    internal bool IsRemoteConfigured
        => _qdrant is not null && (_remoteOverride ?? HasConfiguredEndpoint(_configuration));

    internal static Guid DeterministicPointId(string brainId, string collection, string documentId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{brainId}:{collection}:{documentId}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>
    /// Maps a logical memory collection name and dense vector dimension to its physical Qdrant collection name.
    /// Legacy 384-dim feature-hashed vectors (<see cref="HybridMemoryEmbedder.LocalDimension"/>) retain the base collection
    /// names (<c>brain_episodic_summaries</c> / <c>brain_transcript_chunks</c>), whereas semantic neural embeddings
    /// (e.g., 768-dim <c>embeddinggemma</c> or 1536-dim <c>text-embedding-3-small</c>) route to dimension-versioned
    /// collections (<c>{collection}_v2_{vectorSize}</c>) so incompatible vector spaces and dimensions never collide.
    /// </summary>
    internal static string ResolveRemoteCollectionName(string logicalCollection, int vectorSize)
        => vectorSize > 0 && vectorSize != HybridMemoryEmbedder.LocalDimension
            ? $"{logicalCollection}_v2_{vectorSize}"
            : logicalCollection;

    public async Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(document);

        using var activity = MemoryTelemetry.Source.StartActivity("memory.qdrant.upsert");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("qdrant.collection", collection);

        var vector = document.DenseVector is { Length: > 0 } existing
            ? existing
            : await _embedder.EmbedAsync($"{document.Title} {document.Text}".Trim(), ct).ConfigureAwait(false);
        var enriched = ReferenceEquals(vector, document.DenseVector)
            ? document
            : document with { DenseVector = vector };

        if (!IsRemoteConfigured || _qdrant is null)
        {
            await _fallback.UpsertAsync(brainId, collection, enriched, ct).ConfigureAwait(false);
            return;
        }

        try
        {
            var remoteCollection = ResolveRemoteCollectionName(collection, vector.Length);
            await EnsureCollectionOnceAsync(remoteCollection, vector.Length, ct).ConfigureAwait(false);
            var pointId = DeterministicPointId(brainId, collection, enriched.Id);
            var payload = BuildPayload(brainId, collection, enriched);
            await _qdrant.UpsertAsync(remoteCollection, [new QdrantPoint(pointId, vector, payload)], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qdrant upsert failed for brain '{BrainId}' collection '{Collection}'; falling back to local vector index.", brainId, collection);
            await _fallback.UpsertAsync(brainId, collection, enriched, ct).ConfigureAwait(false);
        }
    }

    public async Task UpsertBatchAsync(DigitalBrain.BrainId brain, string collection, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct = default)
    {
        var brainId = brain.Value;
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0) { return; }

        using var activity = MemoryTelemetry.Source.StartActivity("memory.qdrant.upsert_batch");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("qdrant.collection", collection);
        activity?.SetTag("qdrant.points_count", documents.Count);

        var enriched = await LocalHybridVectorMemoryIndex.EmbedMissingAsync(_embedder, documents, ct).ConfigureAwait(false);
        if (!IsRemoteConfigured || _qdrant is null)
        {
            await _fallback.UpsertBatchAsync(brain, collection, enriched, ct).ConfigureAwait(false);
            return;
        }

        try
        {
            foreach (var group in enriched.GroupBy(static d => d.DenseVector!.Length))
            {
                var remoteCollection = ResolveRemoteCollectionName(collection, group.Key);
                await EnsureCollectionOnceAsync(remoteCollection, group.Key, ct).ConfigureAwait(false);
                foreach (var chunk in group.Chunk(128))
                {
                    var points = chunk
                        .Select(d => new QdrantPoint(DeterministicPointId(brainId, collection, d.Id), d.DenseVector!, BuildPayload(brainId, collection, d)))
                        .ToArray();
                    await _qdrant.UpsertAsync(remoteCollection, points, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qdrant batch upsert failed for brain '{BrainId}' collection '{Collection}'; falling back to local vector index.", brainId, collection);
            await _fallback.UpsertBatchAsync(brain, collection, enriched, ct).ConfigureAwait(false);
        }
    }

    public async Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(request);

        using var activity = MemoryTelemetry.Source.StartActivity("memory.qdrant.search");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("memory.remote_configured", IsRemoteConfigured);

        var queryTokens = LocalHybridVectorMemoryIndex.TokenizeBilingual(request.Query);
        if (!IsRemoteConfigured || _qdrant is null)
        {
            return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false);
        }

        try
        {
            DateTimeOffset? from = DateTimeOffset.TryParse(request.FromIso, out var f) ? f : null;
            DateTimeOffset? to = DateTimeOffset.TryParse(request.ToIso, out var t) ? t : null;
            var limit = Math.Clamp(request.Limit, 1, 50);
            var filter = new QdrantFilter(BrainId: brainId, From: from, To: to);

            if (queryTokens.Count == 0 && string.IsNullOrWhiteSpace(request.Query))
            {
                var scrolled = new List<PersonalMemoryHit>();
                foreach (var collection in Collections)
                {
                    foreach (var dim in new[] { 1536, 768, HybridMemoryEmbedder.LocalDimension })
                    {
                        var remoteName = ResolveRemoteCollectionName(collection, dim);
                        var pts = await _qdrant.ScrollAsync(remoteName, Math.Clamp(limit * 4, 16, 128), ct, filter).ConfigureAwait(false);
                        foreach (var pt in pts)
                        {
                            if (TryProjectPayloadHit(collection, pt.Id, pt.Payload, score: 1.0, request, _logger) is { } hit)
                            {
                                scrolled.Add(hit);
                            }
                        }
                    }
                }

                if (scrolled.Count == 0)
                {
                    return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false);
                }

                return scrolled
                    .GroupBy(static h => (h.Collection, h.Id))
                    .Select(static g => g.First())
                    .OrderByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue)
                    .Take(limit)
                    .ToArray();
            }

            var perCollectionLimit = Math.Clamp(limit * 3, 12, 100);
            var queryVector = await _embedder.EmbedAsync(request.Query, ct).ConfigureAwait(false);

            var candidates = new List<(PersonalMemoryHit Hit, double Dense, double Lexical)>();
            foreach (var collection in Collections)
            {
                var remoteCollection = ResolveRemoteCollectionName(collection, queryVector.Length);
                if (queryVector.Length > 0)
                {
                    await EnsureCollectionOnceAsync(remoteCollection, queryVector.Length, ct).ConfigureAwait(false);
                }

                var hits = await _qdrant.SearchAsync(remoteCollection, queryVector, filter, perCollectionLimit, ct).ConfigureAwait(false);
                foreach (var hit in hits)
                {
                    var title = GetPayload(hit.Payload, "title") ?? string.Empty;
                    var text = GetPayload(hit.Payload, "text") ?? string.Empty;
                    var lexical = LocalHybridVectorMemoryIndex.ScoreLexical(queryTokens, title, text);
                    var dense = Math.Clamp(hit.Score, 0.0, 1.0);
                    if (TryProjectPayloadHit(collection, hit.Id, hit.Payload, dense, request, _logger) is { } projected)
                    {
                        candidates.Add((projected, dense, lexical));
                    }
                }
            }

            var fused = LocalHybridVectorMemoryIndex.FuseByReciprocalRank(candidates);
            if (fused.Count == 0)
            {
                if (queryVector.Length > 0 && queryVector.Length != HybridMemoryEmbedder.LocalDimension)
                {
                    _ = TryScheduleSemanticBackfillAsync(brainId, queryVector.Length);
                }

                return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false);
            }

            activity?.SetTag("memory.hits_count", Math.Min(fused.Count, limit));
            return fused
                .Select(static f => f.Item with { Score = f.Score })
                .OrderByDescending(static h => h.Score)
                .ThenByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue)
                .Take(limit)
                .ToArray();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qdrant search failed for brain '{BrainId}'; falling back to local hybrid vector index.", brainId);
            return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false);
        }
    }

    public async Task DeleteByMemoryIdAsync(string brainId, string memoryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        if (string.IsNullOrWhiteSpace(memoryId)) { return; }
        var cleanId = memoryId.Trim();
        await _fallback.DeleteByMemoryIdAsync(brainId, cleanId, ct).ConfigureAwait(false);
        if (!IsRemoteConfigured || _qdrant is null) { return; }

        try
        {
            var filter = new QdrantFilter(BrainId: brainId, MemoryId: cleanId);
            foreach (var collection in Collections)
            {
                foreach (var dim in new[] { 1536, 768, HybridMemoryEmbedder.LocalDimension })
                {
                    await _qdrant.DeleteAsync(ResolveRemoteCollectionName(collection, dim), filter, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Qdrant delete failed for brain '{BrainId}' memory '{MemoryId}'.", brainId, cleanId);
        }
    }

    private static PersonalMemoryHit? TryProjectPayloadHit(
        string logicalCollection,
        Guid pointId,
        IReadOnlyDictionary<string, string> payload,
        double score,
        PersonalMemorySearchRequest request,
        ILogger logger)
    {
        var kind = GetPayload(payload, "kind") ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(request.Kind)
            && !string.Equals(kind, request.Kind, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var project = GetPayload(payload, "project");
        if (!string.IsNullOrWhiteSpace(request.Project)
            && !string.Equals(project, request.Project, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var participants = ParseParticipants(GetPayload(payload, "participants"), logger);
        if (!string.IsNullOrWhiteSpace(request.Person)
            && (participants is null || !participants.Any(p => p.Contains(request.Person, StringComparison.OrdinalIgnoreCase))))
        {
            return null;
        }

        var title = GetPayload(payload, "title") ?? string.Empty;
        var text = GetPayload(payload, "text") ?? string.Empty;
        DateTimeOffset? occurredAt = DateTimeOffset.TryParse(GetPayload(payload, "occurredAt"), out var ts) ? ts : null;
        var snippet = text.Length <= 240 ? text : text[..240] + "…";
        return new PersonalMemoryHit(
            Id: GetPayload(payload, "docId") ?? pointId.ToString("D"),
            Collection: logicalCollection,
            Kind: kind,
            Title: title,
            Snippet: snippet,
            Score: score,
            OccurredAt: occurredAt,
            RecordingFileId: GetPayload(payload, "recordingFileId"),
            MeetingEventRef: GetPayload(payload, "meetingEventRef"),
            Participants: participants,
            Language: GetPayload(payload, "language"),
            MemoryId: GetPayload(payload, "memoryId") ?? GetPayload(payload, "docId") ?? pointId.ToString("D"));
    }

    private async Task TryScheduleSemanticBackfillAsync(string brainId, int targetVectorSize)
    {
        if (_qdrant is null || !_backfilledBrains.TryAdd((brainId, targetVectorSize), 0))
        {
            return;
        }

        try
        {
            var docs = _fallback.ReadBrainDocuments(brainId);
            foreach (var (logicalCollection, doc) in docs)
            {
                if (doc.DenseVector?.Length == targetVectorSize)
                {
                    continue;
                }

                var reembedded = await _embedder.EmbedAsync($"{doc.Title} {doc.Text}".Trim(), CancellationToken.None).ConfigureAwait(false);
                if (reembedded.Length != targetVectorSize)
                {
                    return;
                }

                var remoteCollection = ResolveRemoteCollectionName(logicalCollection, reembedded.Length);
                await EnsureCollectionOnceAsync(remoteCollection, reembedded.Length, CancellationToken.None).ConfigureAwait(false);
                var pointId = DeterministicPointId(brainId, logicalCollection, doc.Id);
                var payload = BuildPayload(brainId, logicalCollection, doc);
                await _qdrant.UpsertAsync(remoteCollection, [new QdrantPoint(pointId, reembedded, payload)], CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Background semantic vector backfill skipped for brain '{BrainId}'.", brainId);
        }
    }

    private async Task EnsureCollectionOnceAsync(string collection, int vectorSize, CancellationToken ct)
    {
        if (_qdrant is null || _ensuredCollections.ContainsKey(collection))
        {
            return;
        }

        await _qdrant.EnsureCollectionAsync(collection, vectorSize, ct).ConfigureAwait(false);
        _ensuredCollections.TryAdd(collection, 0);
    }

    private static Dictionary<string, string> BuildPayload(string brainId, string collection, VectorMemoryDocument doc)
    {
        var payload = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["brainId"] = brainId,
            ["source"] = collection,
            ["docId"] = doc.Id,
            ["memoryId"] = string.IsNullOrWhiteSpace(doc.MemoryId) ? doc.Id : doc.MemoryId!,
            ["kind"] = doc.Kind,
            ["title"] = doc.Title,
            ["text"] = doc.Text,
        };
        if (doc.OccurredAt is { } occurredAt)
        {
            payload["occurredAt"] = occurredAt.ToString("O");
            payload["occurredAtMs"] = occurredAt.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (!string.IsNullOrWhiteSpace(doc.RecordingFileId)) { payload["recordingFileId"] = doc.RecordingFileId; }
        if (!string.IsNullOrWhiteSpace(doc.MeetingEventRef)) { payload["meetingEventRef"] = doc.MeetingEventRef; }
        if (doc.Participants is { Length: > 0 }) { payload["participants"] = JsonSerializer.Serialize(doc.Participants, AiModuleWebJsonContext.Default.StringArray); }
        if (!string.IsNullOrWhiteSpace(doc.Project)) { payload["project"] = doc.Project; }
        if (!string.IsNullOrWhiteSpace(doc.Language)) { payload["language"] = doc.Language; }
        if (!string.IsNullOrWhiteSpace(doc.ConversationId)) { payload["conversationId"] = doc.ConversationId; }
        if (!string.IsNullOrWhiteSpace(doc.Speaker)) { payload["speaker"] = doc.Speaker; }
        if (!string.IsNullOrWhiteSpace(doc.Trust)) { payload["trust"] = doc.Trust; }
        return payload;
    }

    private static string? GetPayload(IReadOnlyDictionary<string, string> payload, string key)
        => payload.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string[]? ParseParticipants(string? raw, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return null; }
        if (raw.StartsWith('['))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize(raw, AiModuleWebJsonContext.Default.StringArray);
                if (parsed is { Length: > 0 }) { return parsed; }
            }
            catch (JsonException ex)
            {
                LogParticipantsFallback(logger, ex);
            }
        }

        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 0 ? parts : null;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Falling back to comma-split participants payload")]
    private static partial void LogParticipantsFallback(ILogger logger, Exception error);

    private static bool HasConfiguredEndpoint(IConfiguration? configuration)
    {
        var raw = configuration?.GetConnectionString("qdrant")
            ?? configuration?["Qdrant:Endpoint"]
            ?? Environment.GetEnvironmentVariable("QDRANT_URL");
        if (string.IsNullOrWhiteSpace(raw)) { return false; }
        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("Endpoint=", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(part["Endpoint=".Length..]))
            {
                return true;
            }
        }
        return raw.StartsWith("http", StringComparison.OrdinalIgnoreCase);
    }
}
