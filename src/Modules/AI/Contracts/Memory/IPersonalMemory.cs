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
}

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
