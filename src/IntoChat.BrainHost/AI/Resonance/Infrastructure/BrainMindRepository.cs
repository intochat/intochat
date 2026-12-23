using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.Graph;
using IntoChat.Modules.AI.Resonance.Domain;
using IntoChat.State;

namespace IntoChat.Modules.AI.Resonance.Infrastructure;

internal sealed class BrainMindRepository(
    IBrainVectorStore? vectorStore = null,
    IBrainGraphStore? graphStore = null,
    IGraphBCsrStore? csrStore = null,
    IBrainCasStore? casStore = null,
    TimeProvider? clock = null,
    IBrainStateStore? stateStore = null)
{
    internal const string GiStateGrainType = "gi_state";
    internal const string ZettelsJournalKey = "gi_zettels";
    internal const string EpisodeJournalKey = "gi_episode_journal";
    internal const string OverridesJournalKey = "gi_overrides";
    internal const string CommitsJournalKey = "gi_commits";

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly BrainMindJournalPersistence _persistence = new(vectorStore, graphStore, csrStore, stateStore);
    private readonly BrainMindMerkleStore _merkle = new(vectorStore, casStore, stateStore, clock ?? TimeProvider.System);

    public IBrainVectorStore? VectorStore => vectorStore;
    public IBrainGraphStore? GraphStore => graphStore;
    public IGraphBCsrStore? CsrStore => csrStore;
    public IBrainCasStore? CasStore => casStore;
    public IBrainStateStore? StateStore => stateStore;

    public async ValueTask HydrateAggregateAsync(BrainId brain, BrainMindAggregate aggregate, CancellationToken ct)
    {
        var loadedFromCsr = false;
        if (csrStore is not null)
        {
            var payload = await csrStore.TryLoadSnapshotAsync(brain, ct);
            if (payload is { Length: >= 32 })
            {
                lock (aggregate.Arena) { aggregate.Arena.HydrateFromCsrBinary(payload); }
                loadedFromCsr = true;
            }
        }
        if (loadedFromCsr)
        {
            aggregate.RebuildPromotedSignaturesFromArena();
        }
        else if (graphStore is not null)
        {
            var edges = await graphStore.LoadWorkingEdgesAsync(brain, maxEdges: 250_000, ct);
            if (edges.Count > 0) { aggregate.HydrateWorkingEdges(edges); }
        }

        var (zettels, episodes, overrides, commits) = await HydrateFromWalAsync(brain, aggregate, loadedFromCsr, ct);
        await HydrateMissingFromVectorStoreAsync(brain, aggregate, loadedFromCsr, zettels == 0, episodes == 0, overrides == 0, commits == 0, ct);
    }

    public ValueTask<IReadOnlyList<VectorCompassHit>> SearchSpotlightAsync(BrainId brain, float[] centroid, string? lexicalQuery, int topK, CancellationToken ct)
        => vectorStore is null || (centroid.Length == 0 && string.IsNullOrWhiteSpace(lexicalQuery))
            ? ValueTask.FromResult<IReadOnlyList<VectorCompassHit>>([])
            : vectorStore.SearchTopKAsync(brain, collection: null, centroid, lexicalQuery, filter: null, topK: topK, ct);

    public async ValueTask<string> ComputeOrStoreCasAnchorAsync(BrainId brain, string utterance, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(utterance.Trim());
        var sha = casStore is not null
            ? await casStore.PutContentAsync(brain, bytes, ct)
            : Convert.ToHexStringLower(SHA256.HashData(bytes));
        return $"cas:{sha[..16]}";
    }

    public async ValueTask CompactSlabIfSupportedAsync(BrainId brain, CancellationToken ct)
    {
        if (vectorStore is ICompactableVectorStore compactable) { await compactable.CompactSlabAsync(brain, ct); }
    }

    public ValueTask SaveCsrSnapshotAsync(BrainId brain, ResonanceArena arena, CancellationToken ct)
    {
        if (csrStore is null) { return ValueTask.CompletedTask; }
        byte[] payload;
        lock (arena) { payload = arena.ExportCsrBinary(); }
        return csrStore.SaveSnapshotAsync(brain, payload, ct);
    }

    public ValueTask PersistZettelObservationAsync(BrainId brain, ResonanceArena arena, ZettelKnotRecord zettel, string summaryBody, float[] vec, long nowMs, CancellationToken ct)
        => _persistence.PersistZettelObservationAsync(brain, arena, zettel, summaryBody, vec, nowMs, ct);

    public ValueTask PersistSensoryEpisodeAnchorsAsync(BrainId brain, string runId, string contentCid, string utterance, string replyText, IReadOnlyList<string> concepts, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] alignedVec, long nowMs, CancellationToken ct)
        => _persistence.PersistSensoryEpisodeAnchorsAsync(brain, runId, contentCid, utterance, replyText, concepts, toolCalls, alignedVec, nowMs, ct);

    public ValueTask PersistSettledEpisodeJournalAsync(BrainId brain, ResonanceArena arena, CognitiveEpisodeTrace trace, CancellationToken ct)
        => _persistence.PersistSettledEpisodeJournalAsync(brain, arena, trace, ct);

    public ValueTask PersistInhibitionAsync(BrainId brain, ResonanceArena arena, string triggerId, IReadOnlyList<string> retiredKnotIds, float weight, long nowMs, CancellationToken ct)
        => _persistence.PersistInhibitionAsync(brain, arena, triggerId, retiredKnotIds, weight, nowMs, ct);

    public ValueTask UpsertLongTermGraphAsync(BrainId brain, IReadOnlyList<GraphNodeRecord> nodes, IReadOnlyList<GraphEdgeRecord> edges, CancellationToken ct)
        => _persistence.UpsertLongTermGraphAsync(brain, nodes, edges, ct);

    public ValueTask<ConsciousnessDagCommit> CommitMerkleSnapshotAsync(BrainId brain, string normalizedBrainId, byte[] csrBytes, string? parentCid, long tick, int nodeCount, int edgeCount, int newlyPromotedRules, CancellationToken ct)
        => _merkle.CommitMerkleSnapshotAsync(brain, normalizedBrainId, csrBytes, parentCid, tick, nodeCount, edgeCount, newlyPromotedRules, ct);

    public ValueTask<byte[]?> TryAssembleMerkleCommitBytesAsync(ConsciousnessDagCommit commit, CancellationToken ct)
        => _merkle.TryAssembleMerkleCommitBytesAsync(commit, ct);

    private async ValueTask<(int Zettels, int Episodes, int Overrides, int Commits)> HydrateFromWalAsync(
        BrainId brain, BrainMindAggregate aggregate, bool loadedFromCsr, CancellationToken ct)
    {
        if (stateStore is null) { return (0, 0, 0, 0); }
        int zCount = 0, eCount = 0, oCount = 0, cCount = 0;
        try
        {
            await foreach (var seg in stateStore.ReadWalSegmentsAsync(brain, GiStateGrainType, ZettelsJournalKey, ct))
            {
                if (JsonSerializer.Deserialize(seg.Span, ResonanceCheckpointJsonContext.Default.ZettelKnotRecord) is { } z) { aggregate.RestoreZettel(z); zCount++; }
            }

            await foreach (var seg in stateStore.ReadWalSegmentsAsync(brain, GiStateGrainType, EpisodeJournalKey, ct))
            {
                if (JsonSerializer.Deserialize(seg.Span, ResonanceCheckpointJsonContext.Default.PersistedEpisodeJournalWire) is { } ep)
                {
                    aggregate.RecordEpisode(ToEpisodeTrace(ep));
                    eCount++;
                }
            }

            await foreach (var seg in stateStore.ReadWalSegmentsAsync(brain, GiStateGrainType, OverridesJournalKey, ct))
            {
                if (JsonSerializer.Deserialize(seg.Span, ResonanceCheckpointJsonContext.Default.PersistedOverrideTriggerWire) is { } ov)
                { aggregate.RestoreOverride(ov.OverrideId, ov.TriggerKnots ?? [], ov.InhibitedRules ?? [], ov.RawText, ov.TimestampUnixMs, !loadedFromCsr); oCount++; }
            }

            await foreach (var seg in stateStore.ReadWalSegmentsAsync(brain, GiStateGrainType, CommitsJournalKey, ct))
            {
                if (JsonSerializer.Deserialize(seg.Span, ResonanceCheckpointJsonContext.Default.ConsciousnessDagCommit) is { } cm) { aggregate.RestoreCommit(cm); cCount++; }
            }
        }
        catch (JsonException)
        {
            return (zCount, eCount, oCount, cCount);
        }

        return (zCount, eCount, oCount, cCount);
    }

    private async ValueTask HydrateMissingFromVectorStoreAsync(
        BrainId brain, BrainMindAggregate aggregate, bool loadedFromCsr, bool needZettels, bool needEpisodes, bool needOverrides, bool needCommits, CancellationToken ct)
    {
        if (vectorStore is null) { return; }
        try
        {
            if (needZettels) { await RestoreVectorZettelsAsync(brain, aggregate, ct); }
            if (needEpisodes) { await RestoreVectorEpisodesAsync(brain, aggregate, ct); }
            if (needOverrides) { await RestoreVectorOverridesAsync(brain, aggregate, loadedFromCsr, ct); }
            if (needCommits) { await RestoreVectorCommitsAsync(brain, aggregate, ct); }
        }
        catch (JsonException)
        {
            return;
        }
    }

    private async ValueTask RestoreVectorZettelsAsync(BrainId brain, BrainMindAggregate aggregate, CancellationToken ct)
    {
        foreach (var hit in await vectorStore!.SearchTopKAsync(brain, ZettelsJournalKey, ReadOnlyMemory<float>.Empty, null, null, 256, ct))
        {
            if (hit.Metadata?.TryGetValue("zettelJson", out var json) == true && !string.IsNullOrWhiteSpace(json)
                && JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.ZettelKnotRecord) is { } z)
            {
                aggregate.RestoreZettel(z);
            }
        }
    }

    private async ValueTask RestoreVectorEpisodesAsync(BrainId brain, BrainMindAggregate aggregate, CancellationToken ct)
    {
        foreach (var hit in (await vectorStore!.SearchTopKAsync(brain, EpisodeJournalKey, ReadOnlyMemory<float>.Empty, null, null, 512, ct)).OrderBy(static h => h.OccurredAtUnixMs))
        {
            if (hit.Metadata?.TryGetValue("episodeTraceJson", out var json) == true && !string.IsNullOrWhiteSpace(json)
                && JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.PersistedEpisodeJournalWire) is { } ep)
            {
                aggregate.RecordEpisode(ToEpisodeTrace(ep));
            }
        }
    }

    private async ValueTask RestoreVectorOverridesAsync(BrainId brain, BrainMindAggregate aggregate, bool loadedFromCsr, CancellationToken ct)
    {
        foreach (var hit in (await vectorStore!.SearchTopKAsync(brain, OverridesJournalKey, ReadOnlyMemory<float>.Empty, null, null, 128, ct)).OrderBy(static h => h.OccurredAtUnixMs))
        {
            if (hit.Metadata?.TryGetValue("overrideJson", out var json) == true && !string.IsNullOrWhiteSpace(json)
                && JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.PersistedOverrideTriggerWire) is { } ov)
            {
                aggregate.RestoreOverride(ov.OverrideId, ov.TriggerKnots ?? [], ov.InhibitedRules ?? [], ov.RawText, ov.TimestampUnixMs, !loadedFromCsr);
            }
        }
    }

    private async ValueTask RestoreVectorCommitsAsync(BrainId brain, BrainMindAggregate aggregate, CancellationToken ct)
    {
        foreach (var hit in await vectorStore!.SearchTopKAsync(brain, CommitsJournalKey, ReadOnlyMemory<float>.Empty, null, null, 128, ct))
        {
            if (hit.Metadata?.TryGetValue("commitJson", out var json) == true && !string.IsNullOrWhiteSpace(json)
                && JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.ConsciousnessDagCommit) is { } cm)
            {
                aggregate.RestoreCommit(cm);
            }
        }
    }

    private static CognitiveEpisodeTrace ToEpisodeTrace(PersistedEpisodeJournalWire ep)
        => new(
            ep.EpisodeId, ep.Utterance, ep.ReplyText,
            [.. (ep.ToolCalls ?? []).Select(static t => (t.ToolName, t.ArgumentsJson, t.ResultJson))],
            ep.ActiveKnotIds ?? [], ep.CanonicalEmbedding ?? [], ep.TimestampUnixMs);
}
