using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Modules.AI;

namespace IntoChat.Modules.AI.Memory;

[NeuronAlias("ai.personal-memory"), DefaultNeuronType("ai.personal-memory"), DefaultNeuronKey(DefaultKey)]
[Description("Unified personal memory catalog and search engine across all per-memory grains (calls, chats, calendar meetings, Plaud recordings, facts, and standing rules).")]
public interface IPersonalMemory
{
    const string DefaultKey = "main";

    static string Key(string brainId)
    {
        _ = brainId;
        return DefaultKey;
    }

    [Description("Search personal memories (calls, chats, Plaud recordings, Calendar meetings, facts, and rules) via hybrid vector + lexical RRF, returning snippets and MemoryId pointers.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<PersonalMemoryHit[]> Search(PersonalMemorySearchRequest request, CancellationToken ct = default);

    [Description("Read the full authoritative state (including transcript, decisions, and action items) of one memory grain from Blob storage by its MemoryId.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemoryEntryRecord?> ReadEntry(string memoryId, CancellationToken ct = default);

    [Description("List durable memory catalog headers (newest first) across all per-memory grains in this brain.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MemoryCatalogHeader[]> ListEntries(string? kind = null, int skip = 0, int take = 100, CancellationToken ct = default);

    [Description("Persist one durable memory entry into its own IMemoryEntry grain Blob and project pointers into Qdrant and RelateDB.")]
    Task<MemoryEntryRecord> SaveEntry(string memoryId, MemoryEntryWrite entry, CancellationToken ct = default);

    [Description("Persist a batch of memory entries (1-256) into their respective IMemoryEntry grain Blobs with batched embeddings and batched Qdrant/RelateDB pointer projections.")]
    Task<int> SaveBatch(MemoryBatchItem[] entries, MemoryEntity[]? graphEntities = null, MemoryLink[]? graphLinks = null, CancellationToken ct = default);

    [Description("Forget and tombstone a memory entry grain by MemoryId and purge its Qdrant and RelateDB index pointers.")]
    Task<bool> ForgetEntry(string memoryId, CancellationToken ct = default);

    [Description("Rebuild Qdrant vector pointers and RelateDB graph nodes from all active IMemoryEntry grain Blobs registered in this brain's catalog.")]
    Task<int> RebuildIndexes(CancellationToken ct = default);

    [Description("Fetch a collaborator dossier (organization, shared meetings, and open commitments) from RelateDB and personal memory.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default);

    [Description("Read a recording's structured summary, decisions, action items, and transcript from its authoritative memory grain or RelateDB graph.")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<RecordingReadResult?> ReadRecording(string fileId, int? chapterIndex = null, CancellationToken ct = default);

    Task<int> Index(MemoryCollection collection, MemoryDocument[] documents, CancellationToken ct = default);

    Task RecordTurnChunk(
        string conversationId, MemorySourceKind kind, MemoryTrustLevel trust, string title,
        MemoryTurnChunkInput chunk, string[]? participants = null, CancellationToken ct = default);

    Task<EpisodeIngestResult> RecordEpisode(MemoryEpisodeInput episode, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<PersonalTurnContext> BuildTurnContext(string query, int limit = 8, CancellationToken ct = default);

    [Description("Schedule background import of an uploaded Calendar or Plaud .sqlite attachment by attachmentId into durable memory grains, vector indexes, and the RelateDB graph.")]
    Task<string> QueueArchiveImport(string attachmentId, string? fileName = null, string? conversationKey = null, CancellationToken ct = default);

    [Description("List active and completed background memory import jobs and their live progress (done/total/phase).")]
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<Orchestration[]> ListImports(CancellationToken ct = default);

    [Description("Cancel a running or blocked background memory import job by its orchestrationId or attachmentId.")]
    Task<Orchestration?> CancelImport(string workIdOrAttachmentId, string? reason = null, CancellationToken ct = default);
}

public sealed record MemoryBatchItem(string MemoryId, MemoryEntryWrite Entry);
public enum MemorySourceKind { AssistantChat, FriendChat, VoiceVideoCall, PlaudRecording, CalendarMeeting }
public enum MemoryTrustLevel { OwnerDirect, SharedParticipant, ImportedHistory, OwnerRule }
public enum MemoryCollection { Summaries, Chunks }

public sealed record MemoryTurnChunkInput(string ChunkId, string SpeakerId, string SpeakerName, bool IsOwner, string Text, DateTimeOffset OccurredAt);
public sealed record MemoryEpisodeInput(
    string EpisodeId, string ConversationId, MemorySourceKind Kind, MemoryTrustLevel Trust, string Title,
    DateTimeOffset StartedAt, DateTimeOffset EndedAt, string[] Participants, MemoryTurnChunkInput[] Chunks);
public sealed record EpisodeIngestResult(
    string EpisodeId, int SummaryVectorsUpserted, int TranscriptChunksUpserted,
    string[] Decisions, string[] ActionItems, string[] LearnedOwnerPreferences);
public sealed record PersonalTurnContext(string[] LearnedPreferences, string[] GraphContextLines, PersonalMemoryHit[] EpisodicHits);
public sealed record MemoryDocument(
    string Id, string Kind, string Title, string Text, DateTimeOffset? OccurredAt,
    string? RecordingFileId = null, string? MeetingEventRef = null, string[]? Participants = null, string? Language = null);
public sealed record PersonalMemorySearchRequest(
    string Query, string? FromIso = null, string? ToIso = null, string? Person = null, string? Project = null, string? Kind = null, int Limit = 8);
public sealed record PersonalMemoryHit(
    string Id, string Collection, string Kind, string Title, string Snippet, double Score, DateTimeOffset? OccurredAt,
    string? RecordingFileId = null, string? MeetingEventRef = null, string[]? Participants = null, string? Language = null, string? MemoryId = null);
public sealed record PersonBriefResult(string Name, string? Email, string? Organization, int SharedMeetingCount, string[] RecentMeetings, string[] OpenCommitments);
public sealed record RecordingReadResult(string FileId, string Title, string Summary, string[] Decisions, string[] ActionItems, string? ChapterTranscript = null);
