using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Unified voice-optimized personal memory facade (&lt;250ms) combining bilingual EN/RU hybrid vector search
/// (no 14-day decay penalty on historical queries) with RelateDB graph enrichment.
/// </summary>
[NeuronAlias("ai.personal-memory"), DefaultNeuronType("ai.personal-memory"), DefaultNeuronKey(DefaultKey)]
public interface IPersonalMemory
{
    const string DefaultKey = "main";

    static string Key(string brainId)
    {
        _ = brainId;
        return DefaultKey;
    }

    [ReadOnlyCall, Interleaves]
    Task<PersonalMemoryHit[]> Search(PersonalMemorySearchRequest request, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<RecordingReadResult?> ReadRecording(string fileId, int? chapterIndex = null, CancellationToken ct = default);

    /// <summary>
    /// Auto-detects and imports one or more uploaded <c>.sqlite</c> attachments (<c>plaud.sqlite</c>, <c>calendar.sqlite</c>)
    /// owned by the calling brain into its isolated Qdrant partition (<c>brainId</c>) and RelateDB graph (<c>relate.rl</c>).
    /// </summary>
    Task<SqliteAttachmentImportResult> ImportSqliteAttachments(string[] attachmentIds, CancellationToken ct = default);

    /// <summary>Records an immediate turn chunk into this brain's Qdrant transcript chunks + RelateDB episode metadata.</summary>
    Task RecordTurnChunk(
        string conversationId,
        MemorySourceKind kind,
        MemoryTrustLevel trust,
        string title,
        MemoryTurnChunkInput chunk,
        string[]? participants = null,
        CancellationToken ct = default);

    /// <summary>Consolidates a full conversation/call episode into this brain's Qdrant episodic summaries + chunks and RelateDB graph.</summary>
    Task<EpisodeIngestResult> RecordEpisode(MemoryEpisodeInput episode, CancellationToken ct = default);

    /// <summary>Builds time-aware pre-turn personal memory context (learned preferences + RelateDB graph context + Qdrant hybrid recall).</summary>
    [ReadOnlyCall, Interleaves]
    Task<PersonalTurnContext> BuildTurnContext(string query, int limit = 8, CancellationToken ct = default);
}

public enum MemorySourceKind
{
    AssistantChat,
    FriendChat,
    VoiceVideoCall,
    PlaudRecording,
    CalendarMeeting,
}

public enum MemoryTrustLevel
{
    OwnerDirect,
    SharedParticipant,
    ImportedHistory,
}

public sealed record MemoryTurnChunkInput(
    string ChunkId,
    string SpeakerId,
    string SpeakerName,
    bool IsOwner,
    string Text,
    DateTimeOffset OccurredAt);

public sealed record MemoryEpisodeInput(
    string EpisodeId,
    string ConversationId,
    MemorySourceKind Kind,
    MemoryTrustLevel Trust,
    string Title,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string[] Participants,
    MemoryTurnChunkInput[] Chunks);

public sealed record EpisodeIngestResult(
    string EpisodeId,
    int SummaryVectorsUpserted,
    int TranscriptChunksUpserted,
    string[] Decisions,
    string[] ActionItems,
    string[] LearnedOwnerPreferences);

public sealed record PersonalTurnContext(
    string[] LearnedPreferences,
    string[] GraphContextLines,
    PersonalMemoryHit[] EpisodicHits);

public sealed record SqliteAttachmentImportResult(
    int FilesImported,
    int MeetingsProcessed,
    int RecordingsProcessed,
    int MatchedRecordings,
    int SummaryVectorsUpserted,
    int TranscriptChunksUpserted,
    int ActionItemsExtracted,
    int GraphBatchesExecuted);

public sealed record PersonalMemorySearchRequest(
    string Query,
    string? FromIso = null,
    string? ToIso = null,
    string? Person = null,
    string? Project = null,
    string? Kind = null,
    int Limit = 8);

public sealed record PersonalMemoryHit(
    string Id,
    string Collection,
    string Kind,
    string Title,
    string Snippet,
    double Score,
    DateTimeOffset? OccurredAt,
    string? RecordingFileId = null,
    string? MeetingEventRef = null,
    string[]? Participants = null,
    string? Language = null);

public sealed record PersonBriefResult(
    string Name,
    string? Email,
    string? Organization,
    int SharedMeetingCount,
    string[] RecentMeetings,
    string[] OpenCommitments);

public sealed record RecordingReadResult(
    string FileId,
    string Title,
    string Summary,
    string[] Decisions,
    string[] ActionItems,
    string? ChapterTranscript = null);
