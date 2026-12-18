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
        string brainId,
        string conversationId,
        MemorySourceKind kind,
        MemoryTrustLevel trust,
        string title,
        MemoryTurnChunkInput chunk,
        string[]? participants = null,
        IRelateGraph? graph = null,
        string? memoryId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(chunk.Text)) { return; }

        using var activity = MemoryTelemetry.Source.StartActivity("memory.ingest.turn_chunk");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("memory.kind", kind.ToString());

        var kindTag = EpisodeTranscriptDistiller.ToKindTag(kind);
        var trustTag = EpisodeTranscriptDistiller.ToTrustTag(trust);
        var speaker = EpisodeTranscriptDistiller.ResolveSpeaker(chunk);
        var formatted = $"[{chunk.OccurredAt:HH:mm} {speaker}]: {chunk.Text.Trim()}";
        var effectiveParticipants = EpisodeTranscriptDistiller.NormalizeParticipants(participants, speaker);
        var resolvedMemoryId = string.IsNullOrWhiteSpace(memoryId)
            ? IMemoryEntry.NormalizeKey($"conv:{conversationId}")
            : IMemoryEntry.NormalizeKey(memoryId);

        var chunkDoc = new VectorMemoryDocument(
            Id: EpisodeTranscriptDistiller.DeterministicId("chunk", brainId, conversationId, chunk.ChunkId),
            Kind: kindTag,
            Title: string.IsNullOrWhiteSpace(title) ? $"{kindTag} ({chunk.OccurredAt:yyyy-MM-dd})" : title.Trim(),
            Text: formatted,
            OccurredAt: chunk.OccurredAt,
            Participants: effectiveParticipants,
            ConversationId: conversationId,
            Speaker: speaker,
            Trust: trustTag,
            MemoryId: resolvedMemoryId);

        var envelope = new KnowledgeEnvelope(
            BrainId: brainId,
            SourceId: chunkDoc.Id,
            SourceKind: kindTag,
            Collection: IVectorMemoryIndex.TranscriptChunksCollection,
            Title: chunkDoc.Title,
            Text: chunkDoc.Text,
            OccurredAt: chunk.OccurredAt);
        if (_ingestor.IsBlockedByVaultOrPiiGate(envelope, out _))
        {
            return;
        }

        await _ingestor.IngestAsync(envelope, ct).ConfigureAwait(false);
        await vectorIndex.UpsertAsync(brainId, IVectorMemoryIndex.TranscriptChunksCollection, chunkDoc, ct).ConfigureAwait(false);

        if (graph is not null)
        {
            await _graphProjector.UpsertTurnMetadataAsync(brainId, resolvedMemoryId, conversationId, kindTag, chunkDoc.Title, chunk, effectiveParticipants, graph, ct).ConfigureAwait(false);
        }
    }

    public async Task<EpisodeIngestResult> RecordEpisodeAsync(
        string brainId,
        MemoryEpisodeInput episode,
        IRelateGraph? graph = null,
        string? memoryId = null,
        CancellationToken ct = default)
    {
        if (episode.Chunks is not { Length: > 0 })
        {
            return new EpisodeIngestResult(episode.EpisodeId, 0, 0, [], [], []);
        }

        using var activity = MemoryTelemetry.Source.StartActivity("memory.ingest.episode");
        activity?.SetTag("brain.id", brainId);
        activity?.SetTag("memory.episode_id", episode.EpisodeId);
        activity?.SetTag("memory.kind", episode.Kind.ToString());

        var resolvedMemoryId = string.IsNullOrWhiteSpace(memoryId)
            ? IMemoryEntry.NormalizeKey($"ep:{episode.EpisodeId}")
            : IMemoryEntry.NormalizeKey(memoryId);
        var kindTag = EpisodeTranscriptDistiller.ToKindTag(episode.Kind);
        var trustTag = EpisodeTranscriptDistiller.ToTrustTag(episode.Trust);
        var participants = EpisodeTranscriptDistiller.NormalizeParticipants(
            episode.Participants,
            [.. episode.Chunks.Select(EpisodeTranscriptDistiller.ResolveSpeaker)]);

        var windows = EpisodeTranscriptDistiller.BuildChunkWindows(episode.Chunks);
        var chunkDocs = new VectorMemoryDocument[windows.Count];
        for (var i = 0; i < windows.Count; i++)
        {
            var win = windows[i];
            chunkDocs[i] = new VectorMemoryDocument(
                Id: EpisodeTranscriptDistiller.DeterministicId("ep-chunk", brainId, episode.EpisodeId, i.ToString(CultureInfo.InvariantCulture)),
                Kind: kindTag,
                Title: episode.Title,
                Text: win.Text,
                OccurredAt: win.At,
                Participants: participants,
                ConversationId: episode.ConversationId,
                Speaker: win.PrimarySpeaker,
                Trust: trustTag,
                MemoryId: resolvedMemoryId);
        }

        if (chunkDocs.Length > 0)
        {
            await vectorIndex.UpsertBatchAsync(new DigitalBrain.BrainId(brainId), IVectorMemoryIndex.TranscriptChunksCollection, chunkDocs, ct).ConfigureAwait(false);
        }

        var decisions = EpisodeTranscriptDistiller.ExtractDecisions(episode.Chunks);
        var actions = EpisodeTranscriptDistiller.ExtractActions(episode.Chunks);
        var ownerPreferences = EpisodeTranscriptDistiller.ExtractOwnerPreferences(episode.Chunks);
        var summaryText = EpisodeTranscriptDistiller.BuildStructuredSummary(episode, participants, decisions, actions);

        var summaryDoc = new VectorMemoryDocument(
            Id: EpisodeTranscriptDistiller.DeterministicId("ep-sum", brainId, episode.EpisodeId),
            Kind: kindTag,
            Title: episode.Title,
            Text: summaryText,
            OccurredAt: episode.EndedAt != default ? episode.EndedAt : episode.StartedAt,
            Participants: participants,
            ConversationId: episode.ConversationId,
            Trust: trustTag,
            MemoryId: resolvedMemoryId);

        var summaryEnvelope = new KnowledgeEnvelope(
            BrainId: brainId,
            SourceId: summaryDoc.Id,
            SourceKind: kindTag,
            Collection: IVectorMemoryIndex.EpisodicSummariesCollection,
            Title: summaryDoc.Title,
            Text: summaryDoc.Text,
            OccurredAt: summaryDoc.OccurredAt ?? DateTimeOffset.UtcNow);
        if (!_ingestor.IsBlockedByVaultOrPiiGate(summaryEnvelope, out _))
        {
            await _ingestor.IngestAsync(summaryEnvelope, ct).ConfigureAwait(false);
            await vectorIndex.UpsertAsync(brainId, IVectorMemoryIndex.EpisodicSummariesCollection, summaryDoc, ct).ConfigureAwait(false);
        }

        if (graph is not null)
        {
            await _graphProjector.UpsertEpisodeAsync(brainId, resolvedMemoryId, episode, kindTag, summaryText, participants, decisions, actions, ownerPreferences, graph, ct).ConfigureAwait(false);
        }

        return new EpisodeIngestResult(
            EpisodeId: episode.EpisodeId,
            SummaryVectorsUpserted: 1,
            TranscriptChunksUpserted: windows.Count,
            Decisions: decisions,
            ActionItems: actions,
            LearnedOwnerPreferences: ownerPreferences);
    }

    public async Task<PersonalTurnContext> BuildTurnContextAsync(
        string brainId,
        string userQuery,
        DateTimeOffset nowUtc,
        IRelateGraph? graph = null,
        int limit = 8,
        CancellationToken ct = default)
    {
        using var activity = MemoryTelemetry.Source.StartActivity("memory.recall.turn_context");
        activity?.SetTag("brain.id", brainId);
        var window = TemporalQueryWindow.Infer(userQuery, nowUtc);
        activity?.SetTag("memory.temporal_query", window.IsTemporal);
        var effectiveQuery = window.NormalizeRecallQuery(userQuery);

        var hits = await vectorIndex.SearchAsync(
            brainId,
            new PersonalMemorySearchRequest(
                Query: effectiveQuery,
                FromIso: window.From?.ToString("O"),
                ToIso: window.To?.ToString("O"),
                Limit: Math.Clamp(limit, 1, 20)),
            ct).ConfigureAwait(false);

        if (hits.Length == 0 && window.From is not null && !string.IsNullOrWhiteSpace(effectiveQuery))
        {
            hits = await vectorIndex.SearchAsync(
                brainId,
                new PersonalMemorySearchRequest(Query: effectiveQuery, Limit: Math.Clamp(limit, 1, 20)),
                ct).ConfigureAwait(false);
        }

        var (preferences, graphFacts) = graph is not null
            ? await _graphProjector.QueryContextAsync(userQuery, graph, ct).ConfigureAwait(false)
            : ([], []);

        return new PersonalTurnContext(
            LearnedPreferences: preferences,
            GraphContextLines: graphFacts,
            EpisodicHits: hits);
    }

    internal static (DateTimeOffset? From, DateTimeOffset? To, bool IsTemporal) InferTemporalWindow(string? query, DateTimeOffset nowUtc)
    {
        var window = TemporalQueryWindow.Infer(query, nowUtc);
        return (window.From, window.To, window.IsTemporal);
    }

    internal static string[] ExtractOwnerPreferences(IEnumerable<MemoryTurnChunkInput> chunks)
        => EpisodeTranscriptDistiller.ExtractOwnerPreferences(chunks);

    internal static string[] ExtractDecisions(IEnumerable<MemoryTurnChunkInput> chunks)
        => EpisodeTranscriptDistiller.ExtractDecisions(chunks);

    internal static string[] ExtractActions(IEnumerable<MemoryTurnChunkInput> chunks)
        => EpisodeTranscriptDistiller.ExtractActions(chunks);
}
