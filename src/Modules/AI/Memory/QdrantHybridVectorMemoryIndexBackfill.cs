using IntoChat.OS.Modules.Infrastructure.Qdrant;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed partial class QdrantHybridVectorMemoryIndex
{
    private async Task UpsertRemoteBatchesAsync(string brainId, string collection, VectorMemoryDocument[] enriched, CancellationToken ct)
    {
        try
        {
            foreach (var group in enriched.GroupBy(static d => d.DenseVector!.Length))
            {
                var remoteCollection = ResolveRemoteCollectionName(collection, group.Key);
                await EnsureCollectionOnceAsync(remoteCollection, group.Key, ct).ConfigureAwait(false);
                foreach (var chunk in group.Chunk(128))
                {
                    var points = chunk.Select(d => new QdrantPoint(DeterministicPointId(brainId, collection, d.Id), d.DenseVector!, QdrantIndexHelpers.BuildPayload(brainId, collection, d))).ToArray();
                    await _qdrant!.UpsertAsync(remoteCollection, points, ct).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogQdrantBatchUpsertFailed(_logger, ex, brainId, collection);
        }
    }

    private async Task<PersonalMemoryHit[]> ScrollWithoutQueryAsync(string brainId, PersonalMemorySearchRequest request, QdrantFilter filter, int limit, CancellationToken ct)
    {
        var rawPoints = new List<(string Collection, QdrantPoint Point)>();
        foreach (var collection in Collections)
        {
            foreach (var dim in ProbeDimensions)
            {
                var pts = await _qdrant!.ScrollAsync(ResolveRemoteCollectionName(collection, dim), Math.Clamp(limit * 4, 16, 128), ct, filter).ConfigureAwait(false);
                foreach (var pt in pts) { rawPoints.Add((collection, pt)); }
            }
        }

        if (rawPoints.Count == 0) { return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false); }

        var (byCollectionDoc, byMemoryId) = await LoadHydrationLookupIfNeededAsync(brainId, rawPoints.Any(static p => QdrantIndexHelpers.NeedsHydration(p.Point.Payload)), ct).ConfigureAwait(false);
        var scrolled = new List<PersonalMemoryHit>(rawPoints.Count);
        foreach (var (collection, pt) in rawPoints)
        {
            var hydrated = QdrantIndexHelpers.FindHydratedDoc(byCollectionDoc, byMemoryId, collection, pt.Payload);
            if (QdrantIndexHelpers.TryProjectPayloadHit(collection, pt.Id, pt.Payload, 1.0, request, _logger, hydrated) is { } hit) { scrolled.Add(hit); }
        }

        return scrolled.Count == 0
            ? await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false)
            : scrolled.GroupBy(static h => (h.Collection, h.Id)).Select(static g => g.First()).OrderByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue).Take(limit).ToArray();
    }

    private async Task<PersonalMemoryHit[]> HybridSearchAsync(
        string brainId, PersonalMemorySearchRequest request, HashSet<string> queryTokens, QdrantFilter filter, int limit, System.Diagnostics.Activity? activity, CancellationToken ct)
    {
        var perCollectionLimit = Math.Clamp(limit * 3, 12, 100);
        var queryVector = await _embedder.EmbedAsync(request.Query, ct).ConfigureAwait(false);
        var rawHits = new List<(string Collection, QdrantHit Hit)>();

        foreach (var collection in Collections)
        {
            var remoteCollection = ResolveRemoteCollectionName(collection, queryVector.Length);
            if (queryVector.Length > 0) { await EnsureCollectionOnceAsync(remoteCollection, queryVector.Length, ct).ConfigureAwait(false); }
            foreach (var hit in await _qdrant!.SearchAsync(remoteCollection, queryVector, filter, perCollectionLimit, ct).ConfigureAwait(false))
            {
                rawHits.Add((collection, hit));
            }
        }

        var (byCollectionDoc, byMemoryId) = await LoadHydrationLookupIfNeededAsync(brainId, rawHits.Any(static h => QdrantIndexHelpers.NeedsHydration(h.Hit.Payload)), ct).ConfigureAwait(false);
        var candidates = new List<(PersonalMemoryHit Hit, double Dense, double Lexical)>(rawHits.Count);
        foreach (var (collection, hit) in rawHits)
        {
            var hydrated = QdrantIndexHelpers.FindHydratedDoc(byCollectionDoc, byMemoryId, collection, hit.Payload);
            var title = QdrantIndexHelpers.GetPayload(hit.Payload, "title") ?? hydrated?.Title ?? string.Empty;
            var text = QdrantIndexHelpers.GetPayload(hit.Payload, "text") ?? hydrated?.Text ?? string.Empty;
            var lexical = LocalHybridVectorMemoryIndex.ScoreLexical(queryTokens, title, text);
            var dense = Math.Clamp(hit.Score, 0.0, 1.0);
            if (QdrantIndexHelpers.TryProjectPayloadHit(collection, hit.Id, hit.Payload, dense, request, _logger, hydrated) is { } projected) { candidates.Add((projected, dense, lexical)); }
        }

        var fused = LocalHybridVectorMemoryIndex.FuseByReciprocalRank(candidates);
        if (fused.Count == 0)
        {
            if (queryVector.Length > 0 && queryVector.Length != HybridMemoryEmbedder.LocalDimension) { _ = TryScheduleSemanticBackfillAsync(brainId, queryVector.Length); }
            return await _fallback.SearchAsync(brainId, request, ct).ConfigureAwait(false);
        }

        activity?.SetTag("memory.hits_count", Math.Min(fused.Count, limit));
        return fused.Select(static f => f.Item with { Score = f.Score }).OrderByDescending(static h => h.Score).ThenByDescending(static h => h.OccurredAt ?? DateTimeOffset.MinValue).Take(limit).ToArray();
    }

    private async Task<(Dictionary<(string Collection, string DocId), VectorMemoryDocument>? ByCollectionDoc, Dictionary<string, VectorMemoryDocument>? ByMemoryId)> LoadHydrationLookupIfNeededAsync(
        string brainId, bool needed, CancellationToken ct)
    {
        if (!needed) { return (null, null); }
        var docs = await _fallback.ReadBrainDocumentsAsync(brainId, ct).ConfigureAwait(false);
        var byCollectionDoc = new Dictionary<(string Collection, string DocId), VectorMemoryDocument>(docs.Count);
        var byMemoryId = new Dictionary<string, VectorMemoryDocument>(docs.Count, StringComparer.Ordinal);
        foreach (var (logicalCollection, doc) in docs)
        {
            byCollectionDoc[(logicalCollection, doc.Id)] = doc;
            var memId = string.IsNullOrWhiteSpace(doc.MemoryId) ? doc.Id : doc.MemoryId!;
            byMemoryId.TryAdd(memId, doc);
        }

        return (byCollectionDoc, byMemoryId);
    }

    private async Task TryScheduleSemanticBackfillAsync(string brainId, int targetVectorSize)
    {
        if (_qdrant is null || !QdrantIndexHelpers.TryAddBounded(_backfilledBrains, _backfilledOrder, (brainId, targetVectorSize), BoundedCacheCapacity))
        {
            return;
        }

        try
        {
            foreach (var (logicalCollection, doc) in await _fallback.ReadBrainDocumentsAsync(brainId, CancellationToken.None).ConfigureAwait(false))
            {
                if (doc.DenseVector?.Length == targetVectorSize) { continue; }
                var reembedded = await _embedder.EmbedAsync($"{doc.Title} {doc.Text}".Trim(), CancellationToken.None).ConfigureAwait(false);
                if (reembedded.Length != targetVectorSize) { return; }

                var remoteCollection = ResolveRemoteCollectionName(logicalCollection, reembedded.Length);
                await EnsureCollectionOnceAsync(remoteCollection, reembedded.Length, CancellationToken.None).ConfigureAwait(false);
                await _qdrant.UpsertAsync(remoteCollection, [new QdrantPoint(DeterministicPointId(brainId, logicalCollection, doc.Id), reembedded, QdrantIndexHelpers.BuildPayload(brainId, logicalCollection, doc))], CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) { LogSemanticBackfillSkipped(_logger, ex, brainId); }
    }

    private async Task EnsureCollectionOnceAsync(string collection, int vectorSize, CancellationToken ct)
    {
        if (_qdrant is null || _ensuredCollections.ContainsKey(collection)) { return; }
        await _qdrant.EnsureCollectionAsync(collection, vectorSize, ct).ConfigureAwait(false);
        QdrantIndexHelpers.TryAddBounded(_ensuredCollections, _ensuredOrder, collection, BoundedCacheCapacity);
    }
}
