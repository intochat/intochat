using System.ComponentModel;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Canonical kind of a durable per-memory grain aggregate (<see cref="IMemoryEntry"/>).
/// </summary>
public enum MemoryEntryKind
{
    Rule = 0,
    Preference = 1,
    Fact = 2,
    ChatEpisode = 3,
    CallEpisode = 4,
    CalendarMeeting = 5,
    PlaudRecording = 6,
}

/// <summary>
/// One speaker-attributed utterance inside an episodic memory grain's durable Blob state.
/// </summary>
public sealed record MemoryUtterance(
    string TurnId,
    string SpeakerId,
    string SpeakerName,
    bool IsOwner,
    string Text,
    DateTimeOffset OccurredAt);

/// <summary>
/// Durable state of one individual memory record (<c>brain/ai.memory-entry/{memoryId}</c>),
/// persisted as its own atomic Grain State Blob in Azure Storage (<c>os-state</c>) on Cloud
/// or <c>~/.intochat/state/files/platform</c> locally.
/// Qdrant and RelateDB store only search vectors, entity edges, and <see cref="MemoryId"/> pointers back to this grain.
/// </summary>
public sealed record MemoryEntryRecord(
    string MemoryId,
    MemoryEntryKind Kind,
    MemoryTrustLevel Trust,
    string Scope,
    string Title,
    string Summary,
    DateTimeOffset OccurredAt)
{
    public int Importance { get; init; } = 6;
    public string? SourceRef { get; init; }
    public string? MeetingEventRef { get; init; }
    public string? RecordingFileId { get; init; }
    public string? ConversationId { get; init; }
    public string? Language { get; init; }
    public string[] Participants { get; init; } = [];
    public string[] Decisions { get; init; } = [];
    public string[] ActionItems { get; init; } = [];
    public string[] Topics { get; init; } = [];
    public MemoryUtterance[] Transcript { get; init; } = [];
    public DateTimeOffset UpdatedAt { get; init; }
    public bool Deleted { get; init; }
}

/// <summary>
/// Command value object used to create or idempotently update one <see cref="IMemoryEntry"/> grain.
/// </summary>
public sealed record MemoryEntryWrite(
    MemoryEntryKind Kind,
    MemoryTrustLevel Trust,
    string Title,
    string Summary,
    DateTimeOffset OccurredAt,
    string Scope = "owner",
    int Importance = 6,
    string? SourceRef = null,
    string? MeetingEventRef = null,
    string? RecordingFileId = null,
    string? ConversationId = null,
    string? Language = null,
    string[]? Participants = null,
    string[]? Decisions = null,
    string[]? ActionItems = null,
    string[]? Topics = null,
    MemoryUtterance[]? Transcript = null);

/// <summary>
/// Lightweight catalog header kept in the per-brain memory catalog so standing rules resolve in O(1),
/// Settings can browse/filter memories cleanly, and Qdrant/RelateDB indexes can be rebuilt from Grain Blobs at any time.
/// </summary>
public sealed record MemoryCatalogHeader(
    string MemoryId,
    MemoryEntryKind Kind,
    MemoryTrustLevel Trust,
    string Scope,
    string Title,
    string Summary,
    int Importance,
    DateTimeOffset OccurredAt,
    string? SourceRef = null,
    string[]? Participants = null);

[Signal("ai.memory-entry.recorded")]
public sealed record MemoryEntryRecorded(
    string MemoryId,
    MemoryEntryKind Kind,
    MemoryTrustLevel Trust,
    string Scope,
    string Title,
    string Summary,
    int Importance,
    DateTimeOffset OccurredAt,
    string? SourceRef = null,
    string? MeetingEventRef = null,
    string? RecordingFileId = null,
    string? ConversationId = null,
    string[]? Participants = null,
    string[]? Decisions = null,
    string[]? ActionItems = null,
    string[]? Topics = null) : Signal;

[Signal("ai.memory-entry.forgotten")]
public sealed record MemoryEntryForgotten(string MemoryId) : Signal;

/// <summary>
/// Per-memory DDD Aggregate Root (<c>brain/ai.memory-entry/{memoryId}</c>).
/// Each imported meeting, Plaud recording, 1:1/group call transcript, chat episode, fact, or standing rule
/// lives in its own Orleans/DigitalBrain grain state Blob, keeping RAM flat while Qdrant and RelateDB act purely as indexes.
/// </summary>
[NeuronAlias(Type), DefaultNeuronType(Type), DefaultNeuronKey(DefaultKey)]
[Description("Authoritative per-memory grain holding the full transcript, decisions, participants, and metadata of one memory item in durable Blob state.")]
public interface IMemoryEntry
{
    const string Type = "ai.memory-entry";
    const string DefaultKey = "default";

    static NeuronId IdOf(BrainId brain, string memoryId) => new(brain, Type, NormalizeKey(memoryId));

    static string NormalizeKey(string memoryId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memoryId);
        var trimmed = memoryId.Trim();
        var sb = new System.Text.StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' or ':' or '.' ? ch : '_');
        }
        return sb.Length <= 160 ? sb.ToString() : sb.ToString()[..160];
    }

    [Description("Read the full authoritative state (including transcript, decisions, and action items) of one memory grain by its key.")]
    [ReadOnlyCall, Interleaves]
    Task<MemoryEntryRecord?> Read(CancellationToken ct = default);

    [Description("Create or idempotently update this memory entry grain in durable Blob storage.")]
    Task<MemoryEntryRecord> Record(MemoryEntryWrite input, CancellationToken ct = default);

    [Description("Tombstone and forget this memory entry grain.")]
    Task<bool> Forget(CancellationToken ct = default);
}
