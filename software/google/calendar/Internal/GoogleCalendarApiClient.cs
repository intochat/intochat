using System.Globalization;
using System.Net;
using System.Text.Json;
using Google.Software.Calendar.Contracts;

namespace Google.Software.Calendar.Internal;

internal sealed record CalendarEventsPage(
    CalendarEventDto[] Events,
    string? NextPageToken,
    string? NextSyncToken,
    bool SyncTokenExpired);

internal sealed class GoogleCalendarApiClient(HttpClient http)
{
    public async Task<CalendarSummaryDto[]> ListCalendarsAsync(CancellationToken ct = default)
    {
        var calendars = new List<CalendarSummaryDto>();
        string? pageToken = null;

        do
        {
            var url = string.IsNullOrWhiteSpace(pageToken)
                ? "calendar/v3/users/me/calendarList"
                : $"calendar/v3/users/me/calendarList?pageToken={Uri.EscapeDataString(pageToken)}";

            using var response = await http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                {
                    var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? string.Empty : string.Empty;
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }

                    var summary = item.TryGetProperty("summary", out var sProp) ? sProp.GetString() ?? id : id;
                    var primary = item.TryGetProperty("primary", out var pProp) && pProp.ValueKind == JsonValueKind.True;
                    var tz = item.TryGetProperty("timeZone", out var tzProp) ? tzProp.GetString() : null;
                    calendars.Add(new CalendarSummaryDto(id, summary, primary, tz));
                }
            }

            pageToken = doc.RootElement.TryGetProperty("nextPageToken", out var nextProp) ? nextProp.GetString() : null;
        }
        while (!string.IsNullOrWhiteSpace(pageToken));

        return [.. calendars];
    }

    public async Task<CalendarEventsPage> ListEventsPageAsync(
        CalendarSummaryDto calendar,
        string? pageToken = null,
        string? syncToken = null,
        int maxResults = 250,
        CancellationToken ct = default)
    {
        var query = new List<string>
        {
            "singleEvents=true",
            $"maxResults={Math.Clamp(maxResults, 1, 2500).ToString(CultureInfo.InvariantCulture)}",
        };

        if (!string.IsNullOrWhiteSpace(syncToken))
        {
            query.Add($"syncToken={Uri.EscapeDataString(syncToken)}");
        }

        if (!string.IsNullOrWhiteSpace(pageToken))
        {
            query.Add($"pageToken={Uri.EscapeDataString(pageToken)}");
        }

        var url = $"calendar/v3/calendars/{Uri.EscapeDataString(calendar.CalendarId)}/events?{string.Join('&', query)}";
        using var response = await http.GetAsync(url, ct);

        if (response.StatusCode == HttpStatusCode.Gone)
        {
            return new CalendarEventsPage([], null, null, SyncTokenExpired: true);
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        var events = new List<CalendarEventDto>();
        if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                var eventId = item.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(eventId))
                {
                    continue;
                }

                var status = item.TryGetProperty("status", out var stProp) ? stProp.GetString() ?? "confirmed" : "confirmed";
                var summary = item.TryGetProperty("summary", out var sumProp) ? sumProp.GetString() ?? "(Untitled meeting)" : "(Untitled meeting)";
                var description = item.TryGetProperty("description", out var descProp) ? descProp.GetString() : null;
                var location = item.TryGetProperty("location", out var locProp) ? locProp.GetString() : null;
                var recurringId = item.TryGetProperty("recurringEventId", out var recProp) ? recProp.GetString() : null;

                var startUtc = TryParseEventTime(item, "start");
                var endUtc = TryParseEventTime(item, "end");

                string? organizerEmail = null;
                if (item.TryGetProperty("organizer", out var orgProp) && orgProp.ValueKind == JsonValueKind.Object)
                {
                    organizerEmail = orgProp.TryGetProperty("email", out var oe) ? oe.GetString() : null;
                }

                var attendees = new List<CalendarAttendeeDto>();
                if (item.TryGetProperty("attendees", out var attProp) && attProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var att in attProp.EnumerateArray())
                    {
                        var email = att.TryGetProperty("email", out var em) ? em.GetString() ?? string.Empty : string.Empty;
                        if (string.IsNullOrWhiteSpace(email))
                        {
                            continue;
                        }

                        var displayName = att.TryGetProperty("displayName", out var dn) ? dn.GetString() : null;
                        var responseStatus = att.TryGetProperty("responseStatus", out var rs) ? rs.GetString() : null;
                        var isOrganizer = att.TryGetProperty("organizer", out var og) && og.ValueKind == JsonValueKind.True;
                        attendees.Add(new CalendarAttendeeDto(email, displayName, responseStatus, isOrganizer));
                    }
                }

                events.Add(new CalendarEventDto(
                    EventId: eventId,
                    CalendarId: calendar.CalendarId,
                    CalendarName: calendar.Summary,
                    Summary: summary,
                    Description: description,
                    Location: location,
                    StartUtc: startUtc,
                    EndUtc: endUtc,
                    Status: status,
                    RecurringEventId: recurringId,
                    OrganizerEmail: organizerEmail,
                    Attendees: [.. attendees]));
            }
        }

        var nextPage = doc.RootElement.TryGetProperty("nextPageToken", out var npt) ? npt.GetString() : null;
        var nextSync = doc.RootElement.TryGetProperty("nextSyncToken", out var nst) ? nst.GetString() : null;

        return new CalendarEventsPage([.. events], nextPage, nextSync, SyncTokenExpired: false);
    }

    private static DateTimeOffset? TryParseEventTime(JsonElement item, string propertyName)
    {
        if (!item.TryGetProperty(propertyName, out var obj) || obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (obj.TryGetProperty("dateTime", out var dt) && dt.GetString() is { Length: > 0 } dtStr
            && DateTimeOffset.TryParse(dtStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedDt))
        {
            return parsedDt.ToUniversalTime();
        }

        if (obj.TryGetProperty("date", out var d) && d.GetString() is { Length: > 0 } dStr
            && DateTimeOffset.TryParse(dStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedDate))
        {
            return parsedDate.ToUniversalTime();
        }

        return null;
    }
}
