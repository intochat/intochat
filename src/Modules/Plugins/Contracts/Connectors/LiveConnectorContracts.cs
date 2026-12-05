using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Plugins.Connectors;

public sealed record CalendarEventRecord(
    string EventId,
    string CalendarId,
    string Title,
    string? Description,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string[] Attendees);

[Signal("google-calendar.event-synced")]
public sealed record CalendarEventSynced(
    string EventId,
    string CalendarId,
    string Title,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string[] Attendees) : Signal;

[NeuronAlias("google-calendar"), DefaultNeuronType("google-calendar")]
public interface IGoogleCalendar
{
    [ReadOnlyCall]
    Task<CalendarEventRecord[]> ListEvents(DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<CalendarEventRecord?> GetEvent(string eventId, CancellationToken ct = default);

    Task<int> SyncIncremental(CancellationToken ct = default);
}

[Signal("gmail.thread-synced")]
public sealed record EmailThreadSynced(
    string ThreadId,
    string Subject,
    string[] Participants,
    string Snippet,
    DateTimeOffset Timestamp,
    string[] Labels) : Signal;

[Signal("plaud.call-recording-ready")]
public sealed record CallRecordingReady(
    string RecordingId,
    string Title,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    string Transcript,
    string Summary,
    string[] Participants,
    string[] ActionItems,
    string[] Decisions) : Signal;

[NeuronAlias("plaud"), DefaultNeuronType("plaud")]
public interface IPlaudConnector
{
    Task<bool> IngestWebhook(CallRecordingReady payload, CancellationToken ct = default);
    Task<int> SyncFromSqliteCursor(string sqliteConnectionKey, CancellationToken ct = default);
    Task<bool> UploadCallAudio(string fileName, byte[] audioBytes, CancellationToken ct = default);
}

[Signal("x-feed.post-received")]
public sealed record SocialPostReceived(
    string AuthorHandle,
    string PostId,
    string Text,
    string Url,
    DateTimeOffset PostedAt) : Signal;

[NeuronAlias("x-feed"), DefaultNeuronType("x-feed")]
public interface IXFeed
{
    Task<bool> IngestWebhook(SocialPostReceived post, CancellationToken ct = default);
    Task<int> SyncIncremental(CancellationToken ct = default);
}
