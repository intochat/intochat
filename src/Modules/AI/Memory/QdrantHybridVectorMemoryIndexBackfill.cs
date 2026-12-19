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
        var scrolled = new List<PersonalMemoryHit>();
        foreach (var collection in Collections)
        {
            foreach (var dim in ProbeDimensions)
            {
                var pts = await _qdrant!.ScrollAsync(ResolveRemoteCollectionName(collection, dim), Math.Clamp(limit * 4, 16, 128), ct, filter).ConfigureAwait(false);
                foreach (var pt in pts)
                {
                    if (QdrantIndexHelpers.TryProjectPayloadHit(collection, pt.Id, pt.Payload, 1.0, request, _logger) is { } hit) { scrolled.Add(hit); }
                }
            }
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
        var candidates = new List<(PersonalMemoryHit Hit, double Dense, double Lexical)>();

        foreach (var collection in Collections)
        {
            var remoteCollection = ResolveRemoteCollectionName(collection, queryVector.Length);
            if (queryVector.Length > 0) { await EnsureCollectionOnceAsync(remoteCollection, queryVector.Length, ct).ConfigureAwait(false); }
            foreach (var hit in await _qdrant!.SearchAsync(remoteCollection, queryVector, filter, perCollectionLimit, ct).ConfigureAwait(false))
            {
                var lexical = LocalHybridVectorMemoryIndex.ScoreLexical(queryTokens, QdrantIndexHelpers.GetPayload(hit.Payload, "title") ?? string.Empty, QdrantIndexHelpers.GetPayload(hit.Payload, "text") ?? string.Empty);
                var dense = Math.Clamp(hit.Score, 0.0, 1.0);
                if (QdrantIndexHelpers.TryProjectPayloadHit(collection, hit.Id, hit.Payload, dense, request, _logger) is { } projected) { candidates.Add((projected, dense, lexical)); }
            }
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
