using System.Text;
using System.Text.Json;
using IntoChat.Graph;
using IntoChat.State;

namespace IntoChat.Modules.AI.Resonance.Infrastructure;

internal sealed class BrainMindJournalPersistence(
    IBrainVectorStore? vectorStore,
    IBrainGraphStore? graphStore,
    IGraphBCsrStore? csrStore,
    IBrainStateStore? stateStore)
{
    public async ValueTask PersistZettelObservationAsync(
        BrainId brain, ResonanceArena arena, ZettelKnotRecord zettel, string summaryBody, float[] vec, long nowMs, CancellationToken ct)
    {
        var serialized = JsonSerializer.Serialize(zettel, ResonanceCheckpointJsonContext.Default.ZettelKnotRecord);
        if (stateStore is not null)
        {
            await stateStore.AppendWalSegmentAsync(brain, BrainMindRepository.GiStateGrainType, BrainMindRepository.ZettelsJournalKey, Encoding.UTF8.GetBytes(serialized), ct);
        }

        if (vectorStore is not null && vec.Length > 0)
        {
            var meta = stateStore is null ? new Dictionary<string, string>(StringComparer.Ordinal) { ["zettelJson"] = serialized } : null;
            await vectorStore.UpsertBatchAsync(brain, BrainMindRepository.ZettelsJournalKey, [new VectorCompassEntry(zettel.KnotId, "zettel_knot", zettel.KnotId, summaryBody, vec, nowMs, meta)], ct);
        }

        if (csrStore is not null) { await SaveArenaAsync(brain, arena, ct); }

        if (graphStore is not null)
        {
            var edges = zettel.TiedKnotIds.Select(t => new GraphEdgeRecord(t, zettel.KnotId, "TIED_TO", 0.75f, nowMs)).ToArray();
            var nodeProps = new Dictionary<string, object?> { ["summary"] = zettel.Summary, ["zettelJson"] = serialized, ["casSha256"] = zettel.ContentCasSha256, ["quality"] = zettel.QualityScore };
            await graphStore.UpsertGraphBatchAsync(brain, [new GraphNodeRecord(zettel.KnotId, ["Knot", zettel.Modality.ToString()], nodeProps)], edges, ct);
        }
    }

    public async ValueTask PersistSensoryEpisodeAnchorsAsync(
        BrainId brain, string runId, string contentCid, string utterance, string replyText, IReadOnlyList<string> concepts,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] alignedVec, long nowMs, CancellationToken ct)
    {
        if (vectorStore is null || alignedVec.Length == 0) { return; }
        var trimmedReply = string.IsNullOrWhiteSpace(replyText) ? string.Empty : (replyText.Length <= 1800 ? replyText.Trim() : replyText[..1800].Trim());
        var fullBody = string.IsNullOrEmpty(trimmedReply) ? utterance : $"Q: {utterance.Trim()}\nA: {trimmedReply}";
        var meta = new Dictionary<string, string>(StringComparer.Ordinal) { ["runId"] = runId, ["tools"] = string.Join(',', toolCalls.Select(static t => t.ToolName)), ["replySummary"] = trimmedReply };

        await vectorStore.UpsertBatchAsync(
            brain,
            "gi_episodes",
            [
                new VectorCompassEntry(contentCid, "episode_anchor", utterance.Length <= 80 ? utterance : utterance[..80], fullBody, alignedVec, nowMs, meta),
                .. concepts.Where(static c => c.StartsWith("concept:", StringComparison.Ordinal)).Take(6).Select(c => new VectorCompassEntry(c, "concept", c["concept:".Length..], utterance, alignedVec, nowMs)),
            ],
            ct);
    }

    public async ValueTask PersistSettledEpisodeJournalAsync(BrainId brain, ResonanceArena arena, CognitiveEpisodeTrace trace, CancellationToken ct)
    {
        var wire = new PersistedEpisodeJournalWire(trace.EpisodeId, trace.Utterance, trace.ReplyText, [.. trace.ToolCalls.Select(static t => new PersistedToolCallWire(t.ToolName, t.ArgumentsJson, t.ResultJson))], [.. trace.ActiveKnotIds], trace.CanonicalEmbedding, trace.TimestampUnixMs);
        var json = JsonSerializer.Serialize(wire, ResonanceCheckpointJsonContext.Default.PersistedEpisodeJournalWire);

        if (stateStore is not null)
        {
            await stateStore.AppendWalSegmentAsync(brain, BrainMindRepository.GiStateGrainType, BrainMindRepository.EpisodeJournalKey, Encoding.UTF8.GetBytes(json), ct);
        }

        if (vectorStore is not null && trace.CanonicalEmbedding.Length > 0)
        {
            var body = string.IsNullOrWhiteSpace(trace.ReplyText) ? trace.Utterance : $"Q: {trace.Utterance}\nA: {(trace.ReplyText.Length <= 1800 ? trace.ReplyText : trace.ReplyText[..1800])}";
            var meta = stateStore is null ? new Dictionary<string, string>(StringComparer.Ordinal) { ["episodeTraceJson"] = json } : null;
            await vectorStore.UpsertBatchAsync(brain, BrainMindRepository.EpisodeJournalKey, [new VectorCompassEntry($"ep:{trace.EpisodeId}", "episode_journal", trace.Utterance.Length <= 80 ? trace.Utterance : trace.Utterance[..80], body, trace.CanonicalEmbedding, trace.TimestampUnixMs, meta)], ct);
        }

        if (csrStore is not null) { await SaveArenaAsync(brain, arena, ct); }
    }

    public async ValueTask PersistInhibitionAsync(BrainId brain, ResonanceArena arena, string triggerId, IReadOnlyList<string> retiredKnotIds, float weight, long nowMs, CancellationToken ct)
    {
        if (csrStore is not null) { await SaveArenaAsync(brain, arena, ct); }
        if (graphStore is null || retiredKnotIds.Count == 0) { return; }
        var edges = retiredKnotIds.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(r => new GraphEdgeRecord(triggerId, r.Trim(), "INHIBITS", weight, nowMs)).ToArray();
        await graphStore.UpsertGraphBatchAsync(brain, [new GraphNodeRecord(triggerId, ["Inhibition"], new Dictionary<string, object?> { ["timestamp"] = nowMs })], edges, ct);
    }

    private ValueTask SaveArenaAsync(BrainId brain, ResonanceArena arena, CancellationToken ct)
    {
        byte[] payload;
        lock (arena) { payload = arena.ExportCsrBinary(); }
        return csrStore!.SaveSnapshotAsync(brain, payload, ct);
    }

    public async ValueTask UpsertLongTermGraphAsync(BrainId brain, IReadOnlyList<GraphNodeRecord> nodes, IReadOnlyList<GraphEdgeRecord> edges, CancellationToken ct)
    {
        if (graphStore is not null && (nodes.Count > 0 || edges.Count > 0))
        {
            await graphStore.UpsertGraphBatchAsync(brain, nodes, edges, ct);
        }
    }
}
