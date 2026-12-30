using IntoChat.Sdk.Connectors.Connections;
using Orleans;
using Orleans.Concurrency;

namespace Google.Software.Calendar.Contracts;

public sealed class GoogleCalendarOptions
{
    public string ApiBaseUrl { get; set; } = "https://www.googleapis.com/";

    public int MaxResultsPerPage { get; set; } = 250;

    public int DefaultLookbackDays { get; set; } = 365;
}

[GenerateSerializer, Immutable, Alias("google.calendar.summary.dto")]
public sealed record CalendarSummaryDto(
    [property: Id(0)] string CalendarId,
    [property: Id(1)] string Summary,
    [property: Id(2)] bool Primary,
    [property: Id(3)] string? TimeZone = null);

[GenerateSerializer, Immutable, Alias("google.calendar.attendee.dto")]
public sealed record CalendarAttendeeDto(
    [property: Id(0)] string Email,
    [property: Id(1)] string? DisplayName = null,
    [property: Id(2)] string? ResponseStatus = null,
    [property: Id(3)] bool Organizer = false);

[GenerateSerializer, Immutable, Alias("google.calendar.event.dto")]
public sealed record CalendarEventDto(
    [property: Id(0)] string EventId,
    [property: Id(1)] string CalendarId,
    [property: Id(2)] string CalendarName,
    [property: Id(3)] string Summary,
    [property: Id(4)] string? Description,
    [property: Id(5)] string? Location,
    [property: Id(6)] DateTimeOffset? StartUtc,
    [property: Id(7)] DateTimeOffset? EndUtc,
    [property: Id(8)] string Status,
    [property: Id(9)] string? RecurringEventId,
    [property: Id(10)] string? OrganizerEmail,
    [property: Id(11)] CalendarAttendeeDto[] Attendees)
{
    public string CanonicalKey => $"cal:{EventId}";
}

[GenerateSerializer, Immutable, Alias("google.calendar.sync-result.dto")]
public sealed record CalendarSyncResultDto(
    [property: Id(0)] int CalendarsSynced,
    [property: Id(1)] int EventsImported,
    [property: Id(2)] int EventsUpdated,
    [property: Id(3)] int EventsSkippedCancelled,
    [property: Id(4)] DateTimeOffset SyncedAtUtc);

[Signal("google.calendar.meeting-synced")]
[GenerateSerializer, Immutable, Alias("google.calendar.signal.meeting-synced")]
public sealed record CalendarMeetingSynced(
    [property: Id(0)] string CanonicalKey,
    [property: Id(1)] string CalendarId,
    [property: Id(2)] string Summary,
    [property: Id(3)] DateTimeOffset? StartUtc) : Signal;

public interface IGoogleCalendarConnection : IConnection, IGrainWithStringKey
{
    Task<string?> GetAccessTokenAsync(string[]? requiredScopes = null, bool forceRefresh = false, CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IGoogleCalendarSync : INeuron
{
    const string TypeName = "google.calendar.sync";

    Task<CalendarSyncResultDto> SyncNowAsync(CancellationToken ct = default);

    [ReadOnly]
    Task<CalendarEventDto[]> ListEventsAsync(CancellationToken ct = default);

    [ReadOnly]
    Task<Dictionary<string, string>> GetSyncTokensAsync(CancellationToken ct = default);
}
