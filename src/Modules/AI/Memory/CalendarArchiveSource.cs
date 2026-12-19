using System.Globalization;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

internal readonly record struct CalendarEventRow(
    long RowId, string? EventId, string? Title, string? Description, long StartMs, long EndMs,
    string? AttendeesRaw, string? OrganizerEmail, string? SeriesId, bool IsRecurring, string? CalendarId, string? CalendarName);

internal readonly record struct CalendarAttendeeRow(string? EventId, string? Email, string? DisplayName, bool IsOrganizer);

internal sealed partial class CalendarArchiveSource(ILogger<CalendarArchiveSource>? logger = null) : IMemoryArchiveSource
{
    public const int DefaultPageSize = 64;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<CalendarArchiveSource>.Instance;

    public string Id => ISqliteImporters.CalendarId;
    public string Noun => "meetings";
    public string DefaultOwnerId => "ino/ino-memory-import";
    public int PageSize => DefaultPageSize;

    public bool CanImport(SqliteSchema schema) => schema.HasTable("events")
        && schema.ColumnsOf("events") is var c
        && (c.Contains("event_ref") || c.Contains("event_id") || c.Contains("id"))
        && (c.Contains("start_ms") || c.Contains("start_time_ms") || c.Contains("start_at_ms"));

    public async Task<int> CountAsync(SqliteArchive sql, SqliteSchema schema, CancellationToken ct)
        => (await sql.QueryAsync($"SELECT COUNT(*) FROM events WHERE 1=1 {StatusFilter(schema)}", static r => (int)r.Int64(0), maxRows: 1, ct: ct).ConfigureAwait(true)).FirstOrDefault();

    public async Task PrepareAsync(IRelateGraph? graph, CancellationToken ct)
    {
        if (graph is null) { return; }
        try { await graph.Mutate("MATCH (m:Meeting) WHERE m.seriesKey IS NOT NULL AND NOT (m)--() DETACH DELETE m", ct: ct).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OperationCanceledException) { LogCleanupSkipped(_logger, ex); }
    }

    public async Task<MemoryArchivePage> ReadPageAsync(SqliteArchive sql, SqliteSchema schema, IRelateGraph? graph, long afterCursor, CancellationToken ct)
    {
        _ = graph;
        var cols = string.Join(", ", "rowid",
            schema.SelectOrNull("events", "event_ref", "event_id", "id"), schema.SelectOrEmpty("events", "title", "summary", "name"),
            schema.SelectOrNull("events", "description", "notes"), schema.SelectOrNull("events", "start_ms", "start_time_ms", "start_at_ms"),
            schema.SelectOrNull("events", "end_ms", "end_time_ms", "end_at_ms"), schema.SelectOrNull("events", "attendees_emails", "attendees"),
            schema.SelectOrNull("events", "organizer_email", "organizer"), schema.SelectOrNull("events", "recurring_event_id", "series_id"),
            schema.SelectOrNull("events", "recurring"), schema.SelectOrNull("events", "calendar_id"), schema.SelectOrNull("events", "calendar_name"));

        var fetched = await sql.QueryAsync($"SELECT {cols} FROM events WHERE rowid > @p0 {StatusFilter(schema)} ORDER BY rowid LIMIT @p1",
            static r => new CalendarEventRow(r.Int64(0), r.Text(1), r.Text(2), r.Raw(3), r.Int64(4), r.Int64(5), r.Raw(6), r.Text(7), r.Text(8), r.Bool(9), r.Text(10), r.Text(11)),
            [afterCursor.ToString(CultureInfo.InvariantCulture), (DefaultPageSize + 1).ToString(CultureInfo.InvariantCulture)], DefaultPageSize + 1, ct).ConfigureAwait(true);
        if (fetched.Length == 0) { return new MemoryArchivePage(afterCursor, 0, false, [], [], []); }

        var (hasMore, rows) = fetched.Length > DefaultPageSize ? (true, fetched[..DefaultPageSize]) : (false, fetched);
        var attendees = await ReadAttendeesAsync(sql, schema, rows, ct).ConfigureAwait(true);
        var (items, entities, links) = ProjectPage(rows, attendees);
        return new MemoryArchivePage(rows[^1].RowId, rows.Length, hasMore, items, entities, links);
    }

    private static async Task<ILookup<string, CalendarAttendeeRow>> ReadAttendeesAsync(SqliteArchive sql, SqliteSchema schema, CalendarEventRow[] rows, CancellationToken ct)
    {
        var refs = schema.HasTable("event_attendees") ? rows.Select(static r => r.EventId).Where(static id => id is not null).Distinct(StringComparer.Ordinal).ToArray() : [];
        if (refs.Length == 0) { return Array.Empty<CalendarAttendeeRow>().ToLookup(static a => a.EventId!); }
        var ph = string.Join(",", Enumerable.Range(0, refs.Length).Select(static i => $"@p{i}"));
        var attRef = schema.SelectOrNull("event_attendees", "event_ref", "event_id");
        var cols = $"{attRef}, {schema.SelectOrNull("event_attendees", "email")}, {schema.SelectOrNull("event_attendees", "display_name", "name")}, {schema.SelectOrNull("event_attendees", "organizer")}";
        var filter = schema.ColumnsOf("event_attendees").Contains("response_status") ? "AND COALESCE(response_status, 'accepted') != 'declined'" : string.Empty;
        var found = await sql.QueryAsync($"SELECT {cols} FROM event_attendees WHERE {attRef} IN ({ph}) {filter}",
            static r => new CalendarAttendeeRow(r.Text(0), r.Text(1), r.Text(2), r.Bool(3)), refs, 50_000, ct).ConfigureAwait(true);
        return found.Where(static a => a.EventId is not null && a.Email is not null).ToLookup(static a => a.EventId!, StringComparer.Ordinal);
    }

    private static (MemoryBatchItem[] Items, MemoryEntity[] Entities, MemoryLink[] Links) ProjectPage(CalendarEventRow[] rows, ILookup<string, CalendarAttendeeRow> attendees)
    {
        var (items, entities, links) = (new List<MemoryBatchItem>(rows.Length), new Dictionary<string, MemoryEntity>(StringComparer.Ordinal), new HashSet<MemoryLink>());
        foreach (var ev in rows.Where(static r => r.EventId is not null))
        {
            ProjectEvent(ev, attendees[ev.EventId!], items, entities, links);
        }
        return ([.. items], [.. entities.Values], [.. links]);
    }

    private static void ProjectEvent(
        CalendarEventRow ev, IEnumerable<CalendarAttendeeRow> eventAttendees, List<MemoryBatchItem> items,
        Dictionary<string, MemoryEntity> entities, HashSet<MemoryLink> links)
    {
        var (eventId, title) = (ev.EventId!, ev.Title ?? "(untitled meeting)");
        var (start, end) = (DateTimeOffset.FromUnixTimeMilliseconds(ev.StartMs), DateTimeOffset.FromUnixTimeMilliseconds(ev.EndMs));
        var people = MemoryArchiveProjections.CollectCalendarParticipants(eventAttendees.Select(static a => (a.Email, a.DisplayName, a.IsOrganizer)), ev.AttendeesRaw, ev.OrganizerEmail);
        var labels = people.Select(static p => p.Person.Email ?? p.Person.Name).ToArray();
        var summary = labels.Length > 0 ? $"[{start:yyyy-MM-dd HH:mm}–{end:HH:mm}Z | {string.Join(", ", labels)}]\n{title}\n{ev.Description}" : $"[{start:yyyy-MM-dd HH:mm}–{end:HH:mm}Z]\n{title}\n{ev.Description}";

        items.Add(new($"cal:{eventId}", new(MemoryEntryKind.CalendarMeeting, MemoryTrustLevel.ImportedHistory, title, summary.Length > 2000 ? summary[..2000] : summary, start,
            SourceRef: eventId, MeetingEventRef: eventId, Participants: people.Length > 0 ? [.. people.Select(static p => p.Person.Name)] : null)));
        entities[$"Meeting:{eventId}"] = new("Meeting", "eventId", eventId, new Dictionary<string, object?> { ["title"] = title, ["startAtMs"] = ev.StartMs, ["endAtMs"] = ev.EndMs, ["startAt"] = start.ToString("O") });

        if (ev.CalendarId is { } calId)
        {
            entities[$"Calendar:{calId}"] = new("Calendar", "calendarId", calId, new Dictionary<string, object?> { ["name"] = ev.CalendarName ?? calId });
            links.Add(new("Meeting", "eventId", eventId, "IN_CALENDAR", "Calendar", "calendarId", calId));
        }
        if ((ev.SeriesId ?? (ev.IsRecurring ? MemoryArchiveProjections.ExtractIcalInstanceBaseId(eventId) : null)) is { } seriesId)
        {
            entities[$"MeetingSeries:{seriesId}"] = new("MeetingSeries", "seriesId", seriesId, new Dictionary<string, object?> { ["title"] = title });
            links.Add(new("Meeting", "eventId", eventId, "INSTANCE_OF", "MeetingSeries", "seriesId", seriesId));
        }
        foreach (var (p, isOrg) in people)
        {
            IMemoryArchiveSource.UpsertPerson(entities, p);
            links.Add(new("Person", "key", p.Key, "ATTENDED", "Meeting", "eventId", eventId));
            if (isOrg) { links.Add(new("Person", "key", p.Key, "ORGANIZED", "Meeting", "eventId", eventId)); }
        }
    }

    private static string StatusFilter(SqliteSchema schema)
        => schema.ColumnsOf("events").Contains("status") ? "AND COALESCE(status, 'confirmed') != 'cancelled'" : string.Empty;

    [LoggerMessage(Level = LogLevel.Warning, Message = "CalendarArchiveSource cleanup skipped")]
    private static partial void LogCleanupSkipped(ILogger logger, Exception error);
}
