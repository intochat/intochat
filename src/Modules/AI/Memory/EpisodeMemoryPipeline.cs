using System.Globalization;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed class EpisodeMemoryPipeline(
    IVectorMemoryIndex vectorIndex,
    ILogger logger,
    IOsKnowledgeIngestor? ingestor = null)
{
    private readonly EpisodeGraphProjector _graphProjector = new(logger);
    private readonly IOsKnowledgeIngestor _ingestor = ingestor ?? new OsKnowledgeIngestor();

    public async Task RecordInstantTurnChunkAsync(
        string brainId, string conversationId, MemorySourceKind kind, MemoryTrustLevel trust, string title,
        MemoryTurnChunkInput chunk, string[]? participants = null, IRelateGraph? graph = null, string? memoryId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(chunk.Text)) { return; }
        using var activity = MemoryTelemetry.Source.StartActivity("memory.ingest.turn_chunk");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("memory.kind", kind.ToString());

        var (kindTag, speaker) = (EpisodeTranscriptDistiller.ToKindTag(kind), EpisodeTranscriptDistiller.ResolveSpeaker(chunk));
        var effectiveParticipants = EpisodeTranscriptDistiller.NormalizeParticipants(participants, speaker);
        var resolvedMemoryId = string.IsNullOrWhiteSpace(memoryId) ? IMemoryEntry.NormalizeKey($"conv:{conversationId}") : IMemoryEntry.NormalizeKey(memoryId);
        var chunkDoc = new VectorMemoryDocument(
            EpisodeTranscriptDistiller.DeterministicId("chunk", brainId, conversationId, chunk.ChunkId), kindTag,
            string.IsNullOrWhiteSpace(title) ? $"{kindTag} ({chunk.OccurredAt:yyyy-MM-dd})" : title.Trim(),
            $"[{chunk.OccurredAt:HH:mm} {speaker}]: {chunk.Text.Trim()}", chunk.OccurredAt,
            Participants: effectiveParticipants, ConversationId: conversationId, Speaker: speaker,
            Trust: EpisodeTranscriptDistiller.ToTrustTag(trust), MemoryId: resolvedMemoryId);

        if (await TryIngestAndIndexAsync(brainId, IVectorMemoryIndex.TranscriptChunksCollection, chunkDoc, ct).ConfigureAwait(false) && graph is not null)
        {
            await _graphProjector.UpsertTurnMetadataAsync(brainId, resolvedMemoryId, conversationId, kindTag, chunkDoc.Title, chunk, effectiveParticipants, graph, ct).ConfigureAwait(false);
        }
    }

    public async Task<EpisodeIngestResult> RecordEpisodeAsync(
        string brainId, MemoryEpisodeInput episode, IRelateGraph? graph = null, string? memoryId = null, CancellationToken ct = default)
    {
        if (episode.Chunks is not { Length: > 0 }) { return new EpisodeIngestResult(episode.EpisodeId, 0, 0, [], [], []); }
        using var activity = MemoryTelemetry.Source.StartActivity("memory.ingest.episode");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("memory.episode_id", episode.EpisodeId);
        activity?.SetTag("memory.kind", episode.Kind.ToString());

        var resolvedMemoryId = string.IsNullOrWhiteSpace(memoryId) ? IMemoryEntry.NormalizeKey($"ep:{episode.EpisodeId}") : IMemoryEntry.NormalizeKey(memoryId);
        var kindTag = EpisodeTranscriptDistiller.ToKindTag(episode.Kind);
        var trustTag = EpisodeTranscriptDistiller.ToTrustTag(episode.Trust);
        var participants = EpisodeTranscriptDistiller.NormalizeParticipants(episode.Participants, [.. episode.Chunks.Select(EpisodeTranscriptDistiller.ResolveSpeaker)]);
        var windows = EpisodeTranscriptDistiller.BuildChunkWindows(episode.Chunks);
        await UpsertEpisodeChunksAsync(brainId, resolvedMemoryId, episode, kindTag, trustTag, participants, windows, ct).ConfigureAwait(false);

        var (decisions, actions, ownerPreferences) = (EpisodeTranscriptDistiller.ExtractDecisions(episode.Chunks), EpisodeTranscriptDistiller.ExtractActions(episode.Chunks), EpisodeTranscriptDistiller.ExtractOwnerPreferences(episode.Chunks));
        var summaryText = EpisodeTranscriptDistiller.BuildStructuredSummary(episode, participants, decisions, actions);
        var summaryDoc = new VectorMemoryDocument(EpisodeTranscriptDistiller.DeterministicId("ep-sum", brainId, episode.EpisodeId), kindTag, episode.Title, summaryText,
            episode.EndedAt != default ? episode.EndedAt : episode.StartedAt, Participants: participants, ConversationId: episode.ConversationId, Trust: trustTag, MemoryId: resolvedMemoryId);

        _ = await TryIngestAndIndexAsync(brainId, IVectorMemoryIndex.EpisodicSummariesCollection, summaryDoc, ct).ConfigureAwait(false);
        if (graph is not null)
        {
            await _graphProjector.UpsertEpisodeAsync(brainId, resolvedMemoryId, episode, kindTag, summaryText, participants, decisions, actions, ownerPreferences, graph, ct).ConfigureAwait(false);
        }

        return new EpisodeIngestResult(episode.EpisodeId, 1, windows.Count, decisions, actions, ownerPreferences);
    }

    public async Task<PersonalTurnContext> BuildTurnContextAsync(
        string brainId, string userQuery, DateTimeOffset nowUtc, IRelateGraph? graph = null, int limit = 8, CancellationToken ct = default)
    {
        using var activity = MemoryTelemetry.Source.StartActivity("memory.recall.turn_context");
        activity?.SetTag("brain.id", brainId);
        var window = TemporalQueryWindow.Infer(userQuery, nowUtc);
        activity?.SetTag("memory.temporal_query", window.IsTemporal);
        var effectiveQuery = window.NormalizeRecallQuery(userQuery);

        var hits = await vectorIndex.SearchAsync(brainId, new PersonalMemorySearchRequest(effectiveQuery, window.From?.ToString("O"), window.To?.ToString("O"), Limit: Math.Clamp(limit, 1, 20)), ct).ConfigureAwait(false);
        if (hits.Length == 0 && window.From is not null && !string.IsNullOrWhiteSpace(effectiveQuery))
        {
            hits = await vectorIndex.SearchAsync(brainId, new PersonalMemorySearchRequest(effectiveQuery, Limit: Math.Clamp(limit, 1, 20)), ct).ConfigureAwait(false);
        }

        var (preferences, graphFacts) = graph is not null ? await _graphProjector.QueryContextAsync(userQuery, graph, ct).ConfigureAwait(false) : ([], []);
        return new PersonalTurnContext(preferences, graphFacts, hits);
    }

    internal static (DateTimeOffset? From, DateTimeOffset? To, bool IsTemporal) InferTemporalWindow(string? query, DateTimeOffset nowUtc)
    {
        var window = TemporalQueryWindow.Infer(query, nowUtc);
        return (window.From, window.To, window.IsTemporal);
    }

    internal static string[] ExtractOwnerPreferences(IEnumerable<MemoryTurnChunkInput> chunks) => EpisodeTranscriptDistiller.ExtractOwnerPreferences(chunks);
    internal static string[] ExtractDecisions(IEnumerable<MemoryTurnChunkInput> chunks) => EpisodeTranscriptDistiller.ExtractDecisions(chunks);
    internal static string[] ExtractActions(IEnumerable<MemoryTurnChunkInput> chunks) => EpisodeTranscriptDistiller.ExtractActions(chunks);

    private async Task<bool> TryIngestAndIndexAsync(string brainId, string collection, VectorMemoryDocument doc, CancellationToken ct)
    {
        var envelope = new KnowledgeEnvelope(brainId, doc.Id, doc.Kind, collection, doc.Title, doc.Text, doc.OccurredAt ?? DateTimeOffset.UtcNow);
        if (_ingestor.IsBlockedByVaultOrPiiGate(envelope, out _)) { return false; }
        await _ingestor.IngestAsync(envelope, ct).ConfigureAwait(false);
        await vectorIndex.UpsertAsync(brainId, collection, doc, ct).ConfigureAwait(false);
        return true;
    }

    private async Task UpsertEpisodeChunksAsync(
        string brainId, string resolvedMemoryId, MemoryEpisodeInput episode, string kindTag, string trustTag,
        string[] participants, List<TranscriptChunkWindow> windows, CancellationToken ct)
    {
        if (windows.Count == 0) { return; }
        var chunkDocs = new VectorMemoryDocument[windows.Count];
        for (var i = 0; i < windows.Count; i++)
        {
            var win = windows[i];
            chunkDocs[i] = new VectorMemoryDocument(
                EpisodeTranscriptDistiller.DeterministicId("ep-chunk", brainId, episode.EpisodeId, i.ToString(CultureInfo.InvariantCulture)),
                kindTag, episode.Title, win.Text, win.At, Participants: participants, ConversationId: episode.ConversationId,
                Speaker: win.PrimarySpeaker, Trust: trustTag, MemoryId: resolvedMemoryId);
        }

        await vectorIndex.UpsertBatchAsync(new DigitalBrain.BrainId(brainId), IVectorMemoryIndex.TranscriptChunksCollection, chunkDocs, ct).ConfigureAwait(false);
    }
}
