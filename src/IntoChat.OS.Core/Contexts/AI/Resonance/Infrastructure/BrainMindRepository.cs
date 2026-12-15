using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance.Domain;

namespace IntoChat.OS.Modules.AI.Resonance.Infrastructure;

/// <summary>
/// Single DDD Repository Adapter encapsulating all 4 persistence ports (<see cref="SovereignGraphBCsrStore"/>,
/// <see cref="IBrainVectorStore"/>, <see cref="IBrainGraphStore"/>, and <see cref="IBrainCasStore"/> FastCDC Merkle DAG commits)
/// so the <see cref="BrainMindAggregate"/> stays pure cognitive logic.
/// </summary>
internal sealed class BrainMindRepository(
    IBrainVectorStore? vectorStore = null,
    IBrainGraphStore? graphStore = null,
    SovereignGraphBCsrStore? csrStore = null,
    IBrainCasStore? casStore = null,
    TimeProvider? clock = null)
{
    private const int FastCdcChunkMin = 4096;
    private const int FastCdcChunkMax = 32768;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public IBrainVectorStore? VectorStore => vectorStore;
    public IBrainGraphStore? GraphStore => graphStore;
    public SovereignGraphBCsrStore? CsrStore => csrStore;
    public IBrainCasStore? CasStore => casStore;

    public async ValueTask HydrateAggregateAsync(BrainId brain, BrainMindAggregate aggregate, CancellationToken ct)
    {
        var loadedFromCsr = csrStore is not null && await csrStore.TryHydrateArenaAsync(brain, aggregate.Arena, ct).ConfigureAwait(false);
        if (loadedFromCsr)
        {
            aggregate.RebuildPromotedSignaturesFromArena();
        }
        else if (graphStore is not null)
        {
            var edges = await graphStore.LoadWorkingEdgesAsync(brain, maxEdges: 250_000, ct).ConfigureAwait(false);
            if (edges.Count > 0)
            {
                aggregate.HydrateWorkingEdges(edges);
            }
        }

        if (vectorStore is null)
        {
            return;
        }

        try
        {
            var storedZettels = await vectorStore.SearchTopKAsync(brain, "gi_zettels", ReadOnlyMemory<float>.Empty, null, null, 256, ct).ConfigureAwait(false);
            foreach (var hit in storedZettels)
            {
                if (hit.Metadata is not null && hit.Metadata.TryGetValue("zettelJson", out var zJson) && !string.IsNullOrWhiteSpace(zJson))
                {
                    if (JsonSerializer.Deserialize(zJson, ResonanceCheckpointJsonContext.Default.ZettelKnotRecord) is { } zettel)
                    {
                        aggregate.RestoreZettel(zettel);
                    }
                }
            }

            var storedEpisodes = await vectorStore.SearchTopKAsync(brain, "gi_episode_journal", ReadOnlyMemory<float>.Empty, null, null, 512, ct).ConfigureAwait(false);
            foreach (var hit in storedEpisodes.OrderBy(static h => h.OccurredAtUnixMs))
            {
                if (hit.Metadata is not null && hit.Metadata.TryGetValue("episodeTraceJson", out var epJson) && !string.IsNullOrWhiteSpace(epJson))
                {
                    if (JsonSerializer.Deserialize(epJson, ResonanceCheckpointJsonContext.Default.PersistedEpisodeJournalWire) is { } ep)
                    {
                        aggregate.RecordEpisode(new CognitiveEpisodeTrace(
                            ep.EpisodeId,
                            ep.Utterance,
                            ep.ReplyText,
                            [.. (ep.ToolCalls ?? []).Select(static t => (t.ToolName, t.ArgumentsJson, t.ResultJson))],
                            ep.ActiveKnotIds ?? [],
                            ep.CanonicalEmbedding ?? [],
                            ep.TimestampUnixMs));
                    }
                }
            }

            var storedOverrides = await vectorStore.SearchTopKAsync(brain, "gi_overrides", ReadOnlyMemory<float>.Empty, null, null, 128, ct).ConfigureAwait(false);
            foreach (var hit in storedOverrides.OrderBy(static h => h.OccurredAtUnixMs))
            {
                if (hit.Metadata is not null && hit.Metadata.TryGetValue("overrideJson", out var ovJson) && !string.IsNullOrWhiteSpace(ovJson))
                {
                    if (JsonSerializer.Deserialize(ovJson, ResonanceCheckpointJsonContext.Default.PersistedOverrideTriggerWire) is { } ov)
                    {
                        aggregate.RestoreOverride(ov.OverrideId, ov.TriggerKnots ?? [], ov.InhibitedRules ?? [], ov.RawText, ov.TimestampUnixMs, !loadedFromCsr);
                    }
                }
            }

            var storedCommits = await vectorStore.SearchTopKAsync(brain, "gi_commits", ReadOnlyMemory<float>.Empty, null, null, 128, ct).ConfigureAwait(false);
            foreach (var hit in storedCommits)
            {
                if (hit.Metadata is not null && hit.Metadata.TryGetValue("commitJson", out var cmJson) && !string.IsNullOrWhiteSpace(cmJson))
                {
                    if (JsonSerializer.Deserialize(cmJson, ResonanceCheckpointJsonContext.Default.ConsciousnessDagCommit) is { } cm)
                    {
                        aggregate.RestoreCommit(cm);
                    }
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    public async ValueTask<IReadOnlyList<VectorCompassHit>> SearchSpotlightAsync(
        BrainId brain,
        float[] centroid,
        string? lexicalQuery,
        int topK,
        CancellationToken ct)
    {
        if (vectorStore is null || (centroid.Length == 0 && string.IsNullOrWhiteSpace(lexicalQuery)))
        {
            return [];
        }

        return await vectorStore.SearchTopKAsync(brain, collection: null, centroid, lexicalQuery, filter: null, topK: topK, ct).ConfigureAwait(false);
    }

    public async ValueTask<string> ComputeOrStoreCasAnchorAsync(BrainId brain, string utterance, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(utterance.Trim());
        if (casStore is not null)
        {
            var sha = await casStore.PutContentAsync(brain, bytes, ct).ConfigureAwait(false);
            return $"cas:{sha[..16]}";
        }

        var localSha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return $"cas:{localSha[..16]}";
    }

    public async ValueTask PersistZettelObservationAsync(
        BrainId brain,
        ResonanceArena arena,
        ZettelKnotRecord zettel,
        string summaryBody,
        float[] vec,
        long nowMs,
        CancellationToken ct)
    {
        var serialized = JsonSerializer.Serialize(zettel, ResonanceCheckpointJsonContext.Default.ZettelKnotRecord);
        if (vectorStore is not null && vec.Length > 0)
        {
            await vectorStore.UpsertBatchAsync(
                brain,
                "gi_zettels",
                [
                    new VectorCompassEntry(
                        zettel.KnotId,
                        "zettel_knot",
                        zettel.KnotId,
                        summaryBody,
                        vec,
                        nowMs,
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["zettelJson"] = serialized }),
                ],
                ct).ConfigureAwait(false);
        }

        if (csrStore is not null)
        {
            await csrStore.SaveArenaSnapshotAsync(brain, arena, ct).ConfigureAwait(false);
        }

        if (graphStore is not null)
        {
            var edges = zettel.TiedKnotIds
                .Select(t => new GraphEdgeRecord(t, zettel.KnotId, "TIED_TO", 0.75f, nowMs))
                .ToArray();
            await graphStore.UpsertGraphBatchAsync(
                brain,
                [
                    new GraphNodeRecord(
                        zettel.KnotId,
                        ["Knot", zettel.Modality.ToString()],
                        new Dictionary<string, object?>
                        {
                            ["summary"] = zettel.Summary,
                            ["zettelJson"] = serialized,
                            ["casSha256"] = zettel.ContentCasSha256,
                            ["quality"] = zettel.QualityScore,
                        }),
                ],
                edges,
                ct).ConfigureAwait(false);
        }
    }

    public async ValueTask PersistSensoryEpisodeAnchorsAsync(
        BrainId brain,
        string runId,
        string contentCid,
        string utterance,
        string replyText,
        IReadOnlyList<string> concepts,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls,
        float[] alignedVec,
        long nowMs,
        CancellationToken ct)
    {
        if (vectorStore is null || alignedVec.Length == 0)
        {
            return;
        }

        var trimmedReply = string.IsNullOrWhiteSpace(replyText)
            ? string.Empty
            : (replyText.Length <= 1800 ? replyText.Trim() : replyText[..1800].Trim());
        var fullBody = string.IsNullOrEmpty(trimmedReply)
            ? utterance
            : $"Q: {utterance.Trim()}\nA: {trimmedReply}";

        await vectorStore.UpsertBatchAsync(
            brain,
            "gi_episodes",
            [
                new VectorCompassEntry(
                    contentCid,
                    "episode_anchor",
                    utterance.Length <= 80 ? utterance : utterance[..80],
                    fullBody,
                    alignedVec,
                    nowMs,
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["runId"] = runId,
                        ["tools"] = string.Join(',', toolCalls.Select(static t => t.ToolName)),
                        ["replySummary"] = trimmedReply,
                    }),
                .. concepts
                    .Where(static c => c.StartsWith("concept:", StringComparison.Ordinal))
                    .Take(6)
                    .Select(c => new VectorCompassEntry(c, "concept", c["concept:".Length..], utterance, alignedVec, nowMs)),
            ],
            ct).ConfigureAwait(false);
    }

    public async ValueTask PersistSettledEpisodeJournalAsync(
        BrainId brain,
        ResonanceArena arena,
        CognitiveEpisodeTrace trace,
        CancellationToken ct)
    {
        if (vectorStore is not null && trace.CanonicalEmbedding.Length > 0)
        {
            var journalWire = new PersistedEpisodeJournalWire(
                trace.EpisodeId,
                trace.Utterance,
                trace.ReplyText,
                [.. trace.ToolCalls.Select(static t => new PersistedToolCallWire(t.ToolName, t.ArgumentsJson, t.ResultJson))],
                [.. trace.ActiveKnotIds],
                trace.CanonicalEmbedding,
                trace.TimestampUnixMs);
            var serializedTrace = JsonSerializer.Serialize(journalWire, ResonanceCheckpointJsonContext.Default.PersistedEpisodeJournalWire);
            var journalBody = string.IsNullOrWhiteSpace(trace.ReplyText)
                ? trace.Utterance
                : $"Q: {trace.Utterance}\nA: {(trace.ReplyText.Length <= 1800 ? trace.ReplyText : trace.ReplyText[..1800])}";
            await vectorStore.UpsertBatchAsync(
                brain,
                "gi_episode_journal",
                [
                    new VectorCompassEntry(
                        $"ep:{trace.EpisodeId}",
                        "episode_journal",
                        trace.Utterance.Length <= 80 ? trace.Utterance : trace.Utterance[..80],
                        journalBody,
                        trace.CanonicalEmbedding,
                        trace.TimestampUnixMs,
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["episodeTraceJson"] = serializedTrace }),
                ],
                ct).ConfigureAwait(false);
        }

        if (csrStore is not null)
        {
            await csrStore.SaveArenaSnapshotAsync(brain, arena, ct).ConfigureAwait(false);
        }
    }

    public async ValueTask PersistInhibitionAsync(
        BrainId brain,
        ResonanceArena arena,
        string triggerId,
        IReadOnlyList<string> retiredKnotIds,
        float weight,
        long nowMs,
        CancellationToken ct)
    {
        if (csrStore is not null)
        {
            await csrStore.SaveArenaSnapshotAsync(brain, arena, ct).ConfigureAwait(false);
        }

        if (graphStore is not null && retiredKnotIds.Count > 0)
        {
            var edges = retiredKnotIds
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Select(r => new GraphEdgeRecord(triggerId, r.Trim(), "INHIBITS", weight, nowMs))
                .ToArray();
            await graphStore.UpsertGraphBatchAsync(
                brain,
                [new GraphNodeRecord(triggerId, ["Inhibition"], new Dictionary<string, object?> { ["timestamp"] = nowMs })],
                edges,
                ct).ConfigureAwait(false);
        }
    }

    public async ValueTask PersistOverrideAsync(
        BrainId brain,
        ResonanceArena arena,
        string overrideCtxId,
        string[] triggers,
        string[] inhibitedTargets,
        string overrideUtterance,
        float[] vec,
        long nowMs,
        CancellationToken ct)
    {
        if (vectorStore is not null)
        {
            var ovWire = new PersistedOverrideTriggerWire(overrideCtxId, triggers, inhibitedTargets, overrideUtterance, nowMs);
            var ovJson = JsonSerializer.Serialize(ovWire, ResonanceCheckpointJsonContext.Default.PersistedOverrideTriggerWire);
            await vectorStore.UpsertBatchAsync(
                brain,
                "gi_overrides",
                [
                    new VectorCompassEntry(
                        overrideCtxId,
                        "override_trigger",
                        overrideUtterance.Length <= 80 ? overrideUtterance : overrideUtterance[..80],
                        overrideUtterance,
                        vec,
                        nowMs,
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["overrideJson"] = ovJson }),
                ],
                ct).ConfigureAwait(false);
        }

        if (csrStore is not null)
        {
            await csrStore.SaveArenaSnapshotAsync(brain, arena, ct).ConfigureAwait(false);
        }

        if (graphStore is not null && inhibitedTargets.Length > 0)
        {
            var edges = inhibitedTargets.Select(t => new GraphEdgeRecord(overrideCtxId, t, "INHIBITS", -1.0f, nowMs)).ToArray();
            await graphStore.UpsertGraphBatchAsync(
                brain,
                [new GraphNodeRecord(overrideCtxId, ["ContextRay", "Override"], new Dictionary<string, object?> { ["text"] = overrideUtterance })],
                edges,
                ct).ConfigureAwait(false);
        }
    }

    public async ValueTask CompactSlabIfSupportedAsync(BrainId brain, CancellationToken ct)
    {
        if (vectorStore is SlabBrainVectorStore slab)
        {
            await slab.CompactSlabAsync(brain, ct).ConfigureAwait(false);
        }
    }

    public async ValueTask UpsertLongTermGraphAsync(
        BrainId brain,
        IReadOnlyList<GraphNodeRecord> nodes,
        IReadOnlyList<GraphEdgeRecord> edges,
        CancellationToken ct)
    {
        if (graphStore is not null && (nodes.Count > 0 || edges.Count > 0))
        {
            await graphStore.UpsertGraphBatchAsync(brain, nodes, edges, ct).ConfigureAwait(false);
        }
    }

    public async ValueTask SaveCsrSnapshotAsync(BrainId brain, ResonanceArena arena, CancellationToken ct)
    {
        if (csrStore is not null)
        {
            await csrStore.SaveArenaSnapshotAsync(brain, arena, ct).ConfigureAwait(false);
        }
    }

    public async ValueTask<ConsciousnessDagCommit> CommitMerkleSnapshotAsync(
        BrainId brain,
        string normalizedBrainId,
        byte[] csrBytes,
        string? parentCid,
        long tick,
        int nodeCount,
        int edgeCount,
        int newlyPromotedRules,
        CancellationToken ct)
    {
        var shardRanges = ChunkContentDefined(csrBytes);
        var shardCids = new string[shardRanges.Count];

        for (var i = 0; i < shardRanges.Count; i++)
        {
            var slice = csrBytes.AsMemory(shardRanges[i].Offset, shardRanges[i].Length);
            var cid = Convert.ToHexStringLower(SHA256.HashData(slice.Span));
            shardCids[i] = cid;
            if (casStore is not null && !await casStore.HasShardAsync(cid, ct).ConfigureAwait(false))
            {
                await casStore.PutShardAsync(cid, slice, ct).ConfigureAwait(false);
            }
        }

        var nowMs = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        var commitMaterial = $"{normalizedBrainId}|{parentCid ?? "root"}|{tick}|{string.Join(',', shardCids)}";
        var commitCid = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(commitMaterial)));

        var commit = new ConsciousnessDagCommit(
            CommitCid: commitCid,
            ParentCommitCid: parentCid,
            Tick: tick,
            TimestampUnixMs: nowMs,
            KnotCount: nodeCount,
            EdgeCount: edgeCount,
            PromotedRulesCount: newlyPromotedRules,
            ShardCids: shardCids);

        if (vectorStore is not null)
        {
            var commitJson = JsonSerializer.Serialize(commit, ResonanceCheckpointJsonContext.Default.ConsciousnessDagCommit);
            await vectorStore.UpsertBatchAsync(
                brain,
                "gi_commits",
                [
                    new VectorCompassEntry(
                        $"commit:{commitCid}",
                        "dag_commit",
                        commitCid[..12],
                        commitMaterial,
                        HybridMemoryEmbedder.LocalDeterministicEmbed(commitCid),
                        nowMs,
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["commitJson"] = commitJson }),
                ],
                ct).ConfigureAwait(false);
        }

        return commit;
    }

    public async ValueTask<byte[]?> TryAssembleMerkleCommitBytesAsync(ConsciousnessDagCommit commit, CancellationToken ct)
    {
        if (casStore is null)
        {
            return null;
        }

        using var assembled = new MemoryStream();
        foreach (var shardCid in commit.ShardCids)
        {
            var shardBytes = await casStore.GetShardAsync(shardCid, ct).ConfigureAwait(false);
            if (shardBytes is null)
            {
                return null;
            }

            assembled.Write(shardBytes, 0, shardBytes.Length);
        }

        return assembled.ToArray();
    }

    private static List<(int Offset, int Length)> ChunkContentDefined(ReadOnlySpan<byte> data)
    {
        if (data.Length <= FastCdcChunkMin)
        {
            return [(0, data.Length)];
        }

        var chunks = new List<(int, int)>();
        var offset = 0;
        while (offset < data.Length)
        {
            var rem = data.Length - offset;
            if (rem <= FastCdcChunkMin)
            {
                chunks.Add((offset, rem));
                break;
            }

            var pos = offset + FastCdcChunkMin;
            var limit = offset + Math.Min(FastCdcChunkMax, rem);
            uint rolling = 0;
            while (pos < limit)
            {
                rolling = ((rolling << 5) + rolling) ^ data[pos];
                pos++;
                if ((rolling & 0x1FFFU) == 0)
                {
                    break;
                }
            }

            chunks.Add((offset, pos - offset));
            offset = pos;
        }

        return chunks;
    }
}
