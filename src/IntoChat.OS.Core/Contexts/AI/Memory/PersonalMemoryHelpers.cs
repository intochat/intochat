using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI;

/// <summary>Stateless shaping and projection helpers for <see cref="PersonalMemoryNeuron"/>.</summary>
internal static class PersonalMemoryHelpers
{
    public static (MemoryId Id, string Title, MemoryEntryWrite Entry) BuildTurnChunkWrite(
        string conversationId,
        MemorySourceKind kind,
        MemoryTrustLevel trust,
        string title,
        MemoryTurnChunkInput chunk,
        string[]? participants)
    {
        var id = new MemoryId($"conv:{conversationId}");
        var speaker = string.IsNullOrWhiteSpace(chunk.SpeakerName) ? chunk.SpeakerId : chunk.SpeakerName.Trim();
        var effectiveTitle = string.IsNullOrWhiteSpace(title) ? $"Conversation ({chunk.OccurredAt:yyyy-MM-dd})" : title.Trim();
        var utterance = new MemoryUtterance(chunk.ChunkId, chunk.SpeakerId, speaker, chunk.IsOwner, chunk.Text.Trim(), chunk.OccurredAt);
        var entry = new MemoryEntryWrite(
            Kind: MemoryProjectionBuilder.MapSourceKind(kind),
            Trust: trust,
            Title: effectiveTitle,
            Summary: MemoryProjectionBuilder.ClipSummary($"{speaker}: {chunk.Text.Trim()}"),
            OccurredAt: chunk.OccurredAt,
            ConversationId: conversationId,
            Participants: participants,
            Transcript: [utterance]);
        return (id, effectiveTitle, entry);
    }

    public static (MemoryId Id, MemoryEntryWrite Entry) BuildEpisodeWrite(MemoryEpisodeInput episode)
    {
        var id = new MemoryId($"ep:{episode.EpisodeId}");
        var decisions = EpisodeMemoryPipeline.ExtractDecisions(episode.Chunks ?? []);
        var actions = EpisodeMemoryPipeline.ExtractActions(episode.Chunks ?? []);
        var utterances = (episode.Chunks ?? [])
            .Where(static c => !string.IsNullOrWhiteSpace(c.Text))
            .Select(static c => new MemoryUtterance(
                c.ChunkId,
                c.SpeakerId,
                string.IsNullOrWhiteSpace(c.SpeakerName) ? c.SpeakerId : c.SpeakerName.Trim(),
                c.IsOwner,
                c.Text.Trim(),
                c.OccurredAt))
            .ToArray();

        var occurredAt = episode.EndedAt != default ? episode.EndedAt : episode.StartedAt;
        var summaryPreview = MemoryProjectionBuilder.BuildEpisodePreview(episode.Title, utterances, decisions, actions);
        var entry = new MemoryEntryWrite(
            Kind: MemoryProjectionBuilder.MapSourceKind(episode.Kind),
            Trust: episode.Trust,
            Title: string.IsNullOrWhiteSpace(episode.Title) ? episode.EpisodeId : episode.Title.Trim(),
            Summary: summaryPreview,
            OccurredAt: occurredAt,
            SourceRef: episode.EpisodeId,
            ConversationId: episode.ConversationId,
            Participants: episode.Participants,
            Decisions: decisions,
            ActionItems: actions,
            Transcript: utterances);
        return (id, entry);
    }

    public static MemoryBatchItem[] BuildSummaryBatch(MemoryDocument[] documents)
        => documents.Select(static d =>
        {
            var entryKind = d.MeetingEventRef is { Length: > 0 }
                ? MemoryEntryKind.CalendarMeeting
                : d.RecordingFileId is { Length: > 0 }
                    ? MemoryEntryKind.PlaudRecording
                    : MemoryEntryKind.ChatEpisode;
            var memId = d.RecordingFileId is { Length: > 0 } rf
                ? $"plaud:{rf}"
                : d.MeetingEventRef is { Length: > 0 } me
                    ? $"cal:{me}"
                    : d.Id;
            return new MemoryBatchItem(
                memId,
                new MemoryEntryWrite(
                    Kind: entryKind,
                    Trust: MemoryTrustLevel.ImportedHistory,
                    Title: d.Title,
                    Summary: d.Text,
                    OccurredAt: d.OccurredAt ?? DateTimeOffset.UtcNow,
                    SourceRef: d.RecordingFileId ?? d.MeetingEventRef ?? d.Id,
                    MeetingEventRef: d.MeetingEventRef,
                    RecordingFileId: d.RecordingFileId,
                    Language: d.Language,
                    Participants: d.Participants));
        }).ToArray();

    public static VectorMemoryDocument[] BuildChunkVectorDocs(MemoryDocument[] documents)
        => documents.Select(static d =>
        {
            var pointerId = d.RecordingFileId is { Length: > 0 } rf
                ? IMemoryEntry.NormalizeKey($"plaud:{rf}")
                : d.MeetingEventRef is { Length: > 0 } me
                    ? IMemoryEntry.NormalizeKey($"cal:{me}")
                    : IMemoryEntry.NormalizeKey(d.Id);
            return new VectorMemoryDocument(
                d.Id,
                d.Kind,
                d.Title,
                d.Text,
                d.OccurredAt,
                RecordingFileId: d.RecordingFileId,
                MeetingEventRef: d.MeetingEventRef,
                Participants: d.Participants,
                Language: d.Language,
                Trust: "imported_history",
                MemoryId: pointerId);
        }).ToArray();

    public static PersonBriefResult? BuildPersonBrief(
        string nameOrEmail,
        PersonalMemoryHit[] hits,
        string? graphName,
        string? graphEmail,
        string? graphOrg,
        string[] openCommitments)
    {
        if (hits.Length == 0 && graphName is null && graphEmail is null)
        {
            return null;
        }

        var uniqueMeetings = hits
            .GroupBy(static h => h.MeetingEventRef ?? h.RecordingFileId ?? h.MemoryId ?? h.Title, StringComparer.OrdinalIgnoreCase)
            .Select(static g => g.First())
            .ToArray();

        return new PersonBriefResult(
            Name: graphName ?? nameOrEmail.Trim(),
            Email: graphEmail ?? (nameOrEmail.Contains('@', StringComparison.Ordinal) && nameOrEmail.Contains('.', StringComparison.Ordinal) ? nameOrEmail.Trim() : null),
            Organization: graphOrg,
            SharedMeetingCount: uniqueMeetings.Length,
            RecentMeetings: [.. uniqueMeetings.Take(5).Select(static h => h.Title)],
            OpenCommitments: openCommitments);
    }

    public static string? MergeLearnedPreferences(string? existingContent, string[] learnedPreferences, int maxChars)
    {
        var lines = (existingContent ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var changed = false;
        foreach (var pref in learnedPreferences)
        {
            if (!lines.Contains("- " + pref, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add("- " + pref);
                changed = true;
            }
        }

        if (!changed)
        {
            return null;
        }

        var joined = string.Join('\n', lines);
        return joined.Length > maxChars ? joined[^maxChars..] : joined;
    }
}
