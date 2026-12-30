using System.Globalization;
using System.Text;
using Google.Software.Calendar.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Runtime;

namespace Google.Software.Calendar.Internal;

[GenerateSerializer, Alias("google.calendar.sync-state")]
internal sealed class GoogleCalendarSyncState
{
    [Id(0)]
    public Dictionary<string, CalendarEventDto> EventsByKey { get; set; } = new(StringComparer.Ordinal);

    [Id(1)]
    public Dictionary<string, string> SyncTokens { get; set; } = new(StringComparer.Ordinal);

    [Id(2)]
    public Dictionary<string, string> EventFingerprints { get; set; } = new(StringComparer.Ordinal);
}

[GrainType(IGoogleCalendarSync.TypeName)]
internal sealed class GoogleCalendarSync(
    [PersistentState("google-calendar-sync", "brain-state")] IPersistentState<GoogleCalendarSyncState> state,
    GoogleCalendarApiClient api,
    IOptions<GoogleCalendarOptions>? options = null,
    IMemory? injectedMemory = null,
    TimeProvider? timeProvider = null)
    : Neuron<GoogleCalendarSyncState>(state), IGoogleCalendarSync
{
    public async Task<CalendarSyncResultDto> SyncNowAsync(CancellationToken ct = default)
    {
        var maxResults = options?.Value.MaxResultsPerPage ?? 250;
        var calendars = await api.ListCalendarsAsync(ct);

        var imported = 0;
        var updated = 0;
        var skippedCancelled = 0;

        foreach (var calendar in calendars)
        {
            var (calImported, calUpdated, calSkipped) = await SyncCalendarAsync(calendar, maxResults, ct);
            imported += calImported;
            updated += calUpdated;
            skippedCancelled += calSkipped;
        }

        await Store(State);
        var syncedAt = IsAttached ? Clock.GetUtcNow() : (timeProvider ?? TimeProvider.System).GetUtcNow();
        return new CalendarSyncResultDto(
            CalendarsSynced: calendars.Length,
            EventsImported: imported,
            EventsUpdated: updated,
            EventsSkippedCancelled: skippedCancelled,
            SyncedAtUtc: syncedAt);
    }

    public Task<CalendarEventDto[]> ListEventsAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(State.EventsByKey.Values.ToArray());
    }

    public Task<Dictionary<string, string>> GetSyncTokensAsync(CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(new Dictionary<string, string>(State.SyncTokens, StringComparer.Ordinal));
    }

    private async Task<(int Imported, int Updated, int SkippedCancelled)> SyncCalendarAsync(
        CalendarSummaryDto calendar,
        int maxResults,
        CancellationToken ct)
    {
        var syncToken = State.SyncTokens.TryGetValue(calendar.CalendarId, out var existingToken)
            ? existingToken
            : null;

        var result = await FetchAndIngestCalendarAsync(calendar, syncToken, maxResults, ct);
        if (result.SyncTokenExpired)
        {
            State.SyncTokens.Remove(calendar.CalendarId);
            result = await FetchAndIngestCalendarAsync(calendar, syncToken: null, maxResults, ct);
        }

        if (!string.IsNullOrWhiteSpace(result.NextSyncToken))
        {
            State.SyncTokens[calendar.CalendarId] = result.NextSyncToken;
        }

        return (result.Imported, result.Updated, result.SkippedCancelled);
    }

    private async Task<(int Imported, int Updated, int SkippedCancelled, string? NextSyncToken, bool SyncTokenExpired)> FetchAndIngestCalendarAsync(
        CalendarSummaryDto calendar,
        string? syncToken,
        int maxResults,
        CancellationToken ct)
    {
        var imported = 0;
        var updated = 0;
        var skippedCancelled = 0;
        string? pageToken = null;
        string? nextSyncToken = null;

        do
        {
            var page = await api.ListEventsPageAsync(calendar, pageToken, syncToken, maxResults, ct);
            if (page.SyncTokenExpired)
            {
                return (0, 0, 0, null, true);
            }

            foreach (var ev in page.Events)
            {
                if (string.Equals(ev.Status, "cancelled", StringComparison.OrdinalIgnoreCase))
                {
                    skippedCancelled++;
                    continue;
                }

                var canonicalKey = ev.CanonicalKey;
                var fingerprint = ComputeFingerprint(ev);
                var existed = State.EventsByKey.ContainsKey(canonicalKey);

                if (existed
                    && State.EventFingerprints.TryGetValue(canonicalKey, out var previousFingerprint)
                    && string.Equals(previousFingerprint, fingerprint, StringComparison.Ordinal))
                {
                    continue;
                }

                State.EventsByKey[canonicalKey] = ev;
                State.EventFingerprints[canonicalKey] = fingerprint;

                await PersistToMemoryAsync(ev, ct);

                var signal = new CalendarMeetingSynced(canonicalKey, ev.CalendarId, ev.Summary, ev.StartUtc);
                await Emit(signal, ct);
                if (IsAttached && Services.GetService<IGrainSignalSink>() is { } sink)
                {
                    await sink.PublishAsync(Id, signal, ephemeral: false, ct);
                }

                if (existed)
                {
                    updated++;
                }
                else
                {
                    imported++;
                }
            }

            pageToken = page.NextPageToken;
            if (!string.IsNullOrWhiteSpace(page.NextSyncToken))
            {
                nextSyncToken = page.NextSyncToken;
            }
        }
        while (!string.IsNullOrWhiteSpace(pageToken));

        return (imported, updated, skippedCancelled, nextSyncToken, false);
    }

    private async Task PersistToMemoryAsync(CalendarEventDto ev, CancellationToken ct)
    {
        var memory = ResolveMemory();
        if (memory is null)
        {
            return;
        }

        var body = FormatMeetingBody(ev);
        var grounding = new StorageRef(new StorageUri(ev.CanonicalKey), MediaType: "text/calendar");

        await memory.RememberAsync(
            new MemoryDraft(
                Scope: MemoryScope.Brain,
                Kind: "meeting",
                Title: ev.Summary,
                Body: body,
                GroundingRefs: [grounding],
                VerbatimQuote: body,
                Importance: 7),
            ct);
    }

    private IMemory? ResolveMemory()
    {
        if (injectedMemory is not null)
        {
            return injectedMemory;
        }

        if (!IsAttached)
        {
            return null;
        }

        var memId = new NeuronId(Id.Brain, IMemory.TypeName, IMemory.DefaultKey);
        if (ContractGrainBridge.TryResolve(Services, typeof(IMemory), memId, out var bridged) && bridged is IMemory memory)
        {
            return memory;
        }

        if (Services.GetService<INeuronProxies>() is { } proxies)
        {
            try
            {
                return proxies.Get<IMemory>(memId);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        return GrainFactory?.GetGrain<IMemory>(memId.ToString());
    }

    internal static string FormatMeetingBody(CalendarEventDto ev)
    {
        var sb = new StringBuilder();
        sb.Append("Meeting: ").AppendLine(ev.Summary);
        sb.Append("Calendar: ").AppendLine(ev.CalendarName);
        if (ev.StartUtc is { } start)
        {
            sb.Append("Start: ").AppendLine(start.ToString("O", CultureInfo.InvariantCulture));
        }

        if (ev.EndUtc is { } end)
        {
            sb.Append("End: ").AppendLine(end.ToString("O", CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(ev.Location))
        {
            sb.Append("Location: ").AppendLine(ev.Location);
        }

        if (!string.IsNullOrWhiteSpace(ev.RecurringEventId))
        {
            sb.Append("MeetingSeries: ").AppendLine(ev.RecurringEventId);
        }

        if (!string.IsNullOrWhiteSpace(ev.OrganizerEmail))
        {
            sb.Append("Organizer: ").AppendLine(ev.OrganizerEmail);
        }

        if (ev.Attendees.Length > 0)
        {
            var people = ev.Attendees.Select(static a =>
                string.IsNullOrWhiteSpace(a.DisplayName) ? a.Email : $"{a.DisplayName} <{a.Email}>");
            sb.Append("Participants: ").AppendLine(string.Join(", ", people));
        }

        if (!string.IsNullOrWhiteSpace(ev.Description))
        {
            sb.Append("Notes: ").AppendLine(ev.Description.Trim());
        }

        return sb.ToString().TrimEnd();
    }

    private static string ComputeFingerprint(CalendarEventDto ev)
    {
        var attendeeList = string.Join(
            ";",
            ev.Attendees.Select(static a => $"{a.Email}:{a.DisplayName}:{a.ResponseStatus}"));
        return $"{ev.Summary}|{ev.StartUtc?.ToUnixTimeSeconds()}|{ev.EndUtc?.ToUnixTimeSeconds()}|{ev.Location}|{ev.Description}|{ev.Status}|{ev.RecurringEventId}|{ev.OrganizerEmail}|{attendeeList}";
    }
}
