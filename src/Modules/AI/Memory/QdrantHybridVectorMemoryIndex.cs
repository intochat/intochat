using System.Collections.Concurrent;
using DigitalBrain;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed partial class QdrantHybridVectorMemoryIndex : IVectorMemoryIndex
{
    private const int BoundedCacheCapacity = 512;
    private static readonly string[] Collections = [IVectorMemoryIndex.EpisodicSummariesCollection, IVectorMemoryIndex.TranscriptChunksCollection];
    private static readonly int[] ProbeDimensions = [1536, 768, HybridMemoryEmbedder.LocalDimension];

    private readonly LocalHybridVectorMemoryIndex _fallback;
    private readonly IMemoryEmbedder _embedder;
    private readonly IQdrant? _qdrant;
    private readonly IConfiguration? _configuration;
    private readonly ILogger _logger;
    private readonly bool? _remoteOverride;
    private readonly ConcurrentDictionary<string, byte> _ensuredCollections = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _ensuredOrder = new();
    private readonly ConcurrentDictionary<(string BrainId, int VectorSize), byte> _backfilledBrains = new();
    private readonly ConcurrentQueue<(string BrainId, int VectorSize)> _backfilledOrder = new();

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

    internal bool IsRemoteConfigured => _qdrant is not null && (_remoteOverride ?? QdrantIndexHelpers.HasConfiguredEndpoint(_configuration));

    internal static Guid DeterministicPointId(string brainId, string collection, string documentId)
        => QdrantIndexHelpers.DeterministicPointId(brainId, collection, documentId);

    internal static string ResolveRemoteCollectionName(string logicalCollection, int vectorSize)
        => QdrantIndexHelpers.ResolveRemoteCollectionName(logicalCollection, vectorSize);

    public async Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(document);

        using var activity = MemoryTelemetry.Source.StartActivity("memory.qdrant.upsert");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("qdrant.collection", collection);

        await _fallback.UpsertAsync(brainId, collection, document, ct).ConfigureAwait(false);
        if (!IsRemoteConfigured || _qdrant is null) { return; }

        var vector = document.DenseVector is { Length: > 0 } existing ? existing : await _embedder.EmbedAsync($"{document.Title} {document.Text}".Trim(), ct).ConfigureAwait(false);
        var enriched = ReferenceEquals(vector, document.DenseVector) ? document : document with { DenseVector = vector };
        try
        {
            var remoteCollection = ResolveRemoteCollectionName(collection, vector.Length);
            await EnsureCollectionOnceAsync(remoteCollection, vector.Length, ct).ConfigureAwait(false);
            await _qdrant.UpsertAsync(remoteCollection, [new QdrantPoint(DeterministicPointId(brainId, collection, enriched.Id), vector, QdrantIndexHelpers.BuildPayload(brainId, collection, enriched))], ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogQdrantUpsertFailed(_logger, ex, brainId, collection);
        }
    }

    public async Task UpsertBatchAsync(BrainId brain, string collection, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct = default)
    {
        var brainId = brain.Value;
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(documents);
        if (documents.Count == 0) { return; }

        using var activity = MemoryTelemetry.Source.StartActivity("memory.qdrant.upsert_batch");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("qdrant.collection", collection);
        activity?.SetTag("qdrant.points_count", documents.Count);

        await _fallback.UpsertBatchAsync(brain, collection, documents, ct).ConfigureAwait(false);
        if (!IsRemoteConfigured || _qdrant is null) { return; }

        var enriched = await LocalHybridVectorMemoryIndex.EmbedMissingAsync(_embedder, documents, aligner: null, ct).ConfigureAwait(false);
        await UpsertRemoteBatchesAsync(brainId, collection, enriched, ct).ConfigureAwait(false);
    }

    public async Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(request);

        using var activity = MemoryTelemetry.Source.StartActivity("memory.qdrant.search");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("memory.remote_configured", IsRemoteConfigured);

        var queryTokens = LocalHybridVectorMemoryIndex.TokenizeBilingual(request.Query);
        if (!IsRemoteConfigured || _qdrant is null) { return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false); }

        return await ExecuteRemoteSearchSafeAsync(brainId, request, queryTokens, activity, ct).ConfigureAwait(false);
    }

    private async Task<PersonalMemoryHit[]> ExecuteRemoteSearchSafeAsync(
        string brainId, PersonalMemorySearchRequest request, HashSet<string> queryTokens, System.Diagnostics.Activity? activity, CancellationToken ct)
    {
        try
        {
            DateTimeOffset? from = DateTimeOffset.TryParse(request.FromIso, out var f) ? f : null;
            DateTimeOffset? to = DateTimeOffset.TryParse(request.ToIso, out var t) ? t : null;
            var limit = Math.Clamp(request.Limit, 1, 50);
            var filter = new QdrantFilter(BrainId: brainId, From: from, To: to);
            return queryTokens.Count == 0 && string.IsNullOrWhiteSpace(request.Query)
                ? await ScrollWithoutQueryAsync(brainId, request, filter, limit, ct).ConfigureAwait(false)
                : await HybridSearchAsync(brainId, request, queryTokens, filter, limit, activity, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogQdrantSearchFailed(_logger, ex, brainId);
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
                foreach (var dim in ProbeDimensions) { await _qdrant.DeleteAsync(ResolveRemoteCollectionName(collection, dim), filter, ct).ConfigureAwait(false); }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { LogQdrantDeleteFailed(_logger, ex, brainId, cleanId); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Qdrant upsert failed for brain '{BrainId}' collection '{Collection}'; local slab already updated.")]
    private static partial void LogQdrantUpsertFailed(ILogger logger, Exception error, string brainId, string collection);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Qdrant batch upsert failed for brain '{BrainId}' collection '{Collection}'; local slab already updated.")]
    private static partial void LogQdrantBatchUpsertFailed(ILogger logger, Exception error, string brainId, string collection);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Qdrant search failed for brain '{BrainId}'; falling back to local slab vector index.")]
    private static partial void LogQdrantSearchFailed(ILogger logger, Exception error, string brainId);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Qdrant delete failed for brain '{BrainId}' memory '{MemoryId}'.")]
    private static partial void LogQdrantDeleteFailed(ILogger logger, Exception error, string brainId, string memoryId);
    [LoggerMessage(Level = LogLevel.Debug, Message = "Background semantic vector backfill skipped for brain '{BrainId}'.")]
    private static partial void LogSemanticBackfillSkipped(ILogger logger, Exception error, string brainId);
}
