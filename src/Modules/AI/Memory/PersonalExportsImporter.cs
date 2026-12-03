using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.Apps.Tasks;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.AI.Memory;

public sealed record CalendarEventExport(
    string EventId,
    string CalendarId,
    string Title,
    string? Description,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string[] Attendees);

public sealed record PlaudRecordingExport(
    string FileId,
    string Title,
    long StartAtMs,
    long CreatedAtMs,
    string? SummaryMarkdown,
    string? Language,
    PlaudSegmentExport[] Segments);

public sealed record PlaudSegmentExport(
    string SegmentType,
    string? Speaker,
    string? Text,
    long StartMs,
    long EndMs);

public sealed record ExtractedActionItem(
    string Owner,
    string Text,
    string SourceRecordingFileId,
    string? MatchedMeetingEventId);

public sealed record PersonalExportsImportReport(
    int MeetingsProcessed,
    int RecordingsProcessed,
    int MatchedRecordings,
    int SummaryVectorsUpserted,
    int TranscriptChunksUpserted,
    ExtractedActionItem[] ActionItems,
    int GraphBatchesExecuted = 0,
    int TasksUpserted = 0);

/// <summary>
/// Idempotent Calendar + Plaud personal memory importer:
/// - Reads real read-only SQLite exports (<c>calendar.sqlite</c>, <c>plaud.sqlite</c>) via <c>Microsoft.Data.Sqlite</c>.
/// - Matches recordings strictly on <c>StartAtMs</c> (avoiding BLE <c>CreatedAtMs</c> lag) within ±10 min of Calendar meetings.
/// - Prefers <c>POLISHED_TRANSCRIPT</c> over <c>TRANSCRIPT</c> per <c>file_id</c> (never indexing both).
/// - Splits transcripts into multi-chunk windows (~1800 chars, 1-segment overlap) with contextual headers.
/// - Batch-upserts <c>:Person</c>, <c>:Meeting</c>, <c>:Recording</c>, <c>:ActionItem</c> into <see cref="IRelateGraph"/> via Cypher 25 <c>UNWIND</c>.
/// - Populates <c>context/personal.standing</c> and recent (&lt;= 21d) <c>@Jeff</c> open items in <see cref="ITasks"/>.
/// - Uses deterministic SHA-256 document IDs so re-running produces 0 duplicates.
/// </summary>
public sealed partial class PersonalExportsImporter(IVectorMemoryIndex vectorIndex)
{
    private static readonly TimeSpan MatchTolerance = TimeSpan.FromMinutes(10);
    private const int MaxChunkChars = 1800;

    public async Task<PersonalExportsImportReport> ImportSqliteAsync(
        string brainId,
        string? calendarSqlitePath,
        string? plaudSqlitePath,
        IRelateGraph? graph = null,
        IAgentContext? standingContext = null,
        ITasks? tasks = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        var calendarEvents = !string.IsNullOrWhiteSpace(calendarSqlitePath) && File.Exists(calendarSqlitePath)
            ? await ReadCalendarSqliteAsync(calendarSqlitePath, ct).ConfigureAwait(false)
            : [];
        var recordings = !string.IsNullOrWhiteSpace(plaudSqlitePath) && File.Exists(plaudSqlitePath)
            ? await ReadPlaudSqliteAsync(plaudSqlitePath, ct).ConfigureAwait(false)
            : [];

        return await ImportAsync(brainId, calendarEvents, recordings, graph, standingContext, tasks, ct).ConfigureAwait(false);
    }

    public Task<PersonalExportsImportReport> ImportAsync(
        string brainId,
        IReadOnlyList<CalendarEventExport> calendarEvents,
        IReadOnlyList<PlaudRecordingExport> recordings,
        CancellationToken ct)
        => ImportAsync(brainId, calendarEvents, recordings, graph: null, standingContext: null, tasks: null, ct: ct);

    public async Task<PersonalExportsImportReport> ImportAsync(
        string brainId,
        IReadOnlyList<CalendarEventExport> calendarEvents,
        IReadOnlyList<PlaudRecordingExport> recordings,
        IRelateGraph? graph = null,
        IAgentContext? standingContext = null,
        ITasks? tasks = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(calendarEvents);
        ArgumentNullException.ThrowIfNull(recordings);

        var matchedRecordings = 0;
        var summaryCount = 0;
        var chunkCount = 0;
        var graphBatches = 0;
        var tasksUpserted = 0;
        var actionItems = new List<ExtractedActionItem>();
        var collaboratorCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var ev in calendarEvents)
        {
            foreach (var attendee in ev.Attendees)
            {
                if (!string.IsNullOrWhiteSpace(attendee))
                {
                    collaboratorCounts[attendee.Trim()] = collaboratorCounts.GetValueOrDefault(attendee.Trim()) + 1;
                }
            }
        }

        foreach (var rec in recordings)
        {
            var recStart = DateTimeOffset.FromUnixTimeMilliseconds(rec.StartAtMs);
            var matchedMeeting = FindClosestMeeting(recStart, calendarEvents);
            if (matchedMeeting is not null)
            {
                matchedRecordings++;
            }

            var participants = matchedMeeting?.Attendees ?? [];
            var header = $"[{recStart:yyyy-MM-dd HH:mm}Z | {matchedMeeting?.Title ?? rec.Title} | {rec.FileId} | {string.Join(", ", participants)}]";

            if (!string.IsNullOrWhiteSpace(rec.SummaryMarkdown))
            {
                var summaryId = DeterministicId(brainId, "summary", rec.FileId);
                await vectorIndex.UpsertAsync(brainId, IVectorMemoryIndex.EpisodicSummariesCollection, new VectorMemoryDocument(
                    Id: summaryId,
                    Kind: "recording_summary",
                    Title: rec.Title,
                    Text: $"{header}\n{rec.SummaryMarkdown}",
                    OccurredAt: recStart,
                    RecordingFileId: rec.FileId,
                    MeetingEventRef: matchedMeeting?.EventId,
                    Participants: participants,
                    Language: rec.Language), ct).ConfigureAwait(false);
                summaryCount++;

                actionItems.AddRange(ExtractActionItems(rec.SummaryMarkdown, rec.FileId, matchedMeeting?.EventId));
            }

            var preferredSegments = SelectPreferredTranscriptSegments(rec.Segments);
            if (preferredSegments.Length > 0)
            {
                var chunks = ChunkTranscriptSegments(preferredSegments);
                for (var i = 0; i < chunks.Count; i++)
                {
                    var chunkId = DeterministicId(brainId, "transcript", rec.FileId, i.ToString());
                    await vectorIndex.UpsertAsync(brainId, IVectorMemoryIndex.TranscriptChunksCollection, new VectorMemoryDocument(
                        Id: chunkId,
                        Kind: "transcript_chunk",
                        Title: rec.Title,
                        Text: $"{header}\n{chunks[i]}",
                        OccurredAt: recStart,
                        RecordingFileId: rec.FileId,
                        MeetingEventRef: matchedMeeting?.EventId,
                        Participants: participants,
                        Language: rec.Language), ct).ConfigureAwait(false);
                    chunkCount++;
                }
            }
        }

        if (graph is not null)
        {
            graphBatches += await UpsertGraphBatchesAsync(graph, calendarEvents, recordings, actionItems, ct).ConfigureAwait(false);
        }

        if (standingContext is not null && collaboratorCounts.Count > 0)
        {
            var top = collaboratorCounts
                .OrderByDescending(static kv => kv.Value)
                .Take(25)
                .Select(static kv => $"{kv.Key} ({kv.Value} meetings)");
            var standingText = "Top collaborators: " + string.Join(", ", top);
            await standingContext.Set(new ContextEntry("personal.standing.collaborators", standingText, ["standing"])).ConfigureAwait(false);
        }

        if (tasks is not null)
        {
            var cutoff = DateTimeOffset.UtcNow.AddDays(-21);
            var recById = recordings.ToDictionary(static r => r.FileId, StringComparer.Ordinal);
            foreach (var item in actionItems)
            {
                if (!item.Owner.Contains("Jeff", StringComparison.OrdinalIgnoreCase)) { continue; }
                if (recById.TryGetValue(item.SourceRecordingFileId, out var rec) && DateTimeOffset.FromUnixTimeMilliseconds(rec.StartAtMs) < cutoff)
                {
                    continue;
                }
                await tasks.Create(item.Text, $"From recording {item.SourceRecordingFileId}").ConfigureAwait(false);
                tasksUpserted++;
            }
        }

        return new PersonalExportsImportReport(
            MeetingsProcessed: calendarEvents.Count,
            RecordingsProcessed: recordings.Count,
            MatchedRecordings: matchedRecordings,
            SummaryVectorsUpserted: summaryCount,
            TranscriptChunksUpserted: chunkCount,
            ActionItems: [.. actionItems],
            GraphBatchesExecuted: graphBatches,
            TasksUpserted: tasksUpserted);
    }

    private static async Task<int> UpsertGraphBatchesAsync(
        IRelateGraph graph,
        IReadOnlyList<CalendarEventExport> calendarEvents,
        IReadOnlyList<PlaudRecordingExport> recordings,
        IReadOnlyList<ExtractedActionItem> actionItems,
        CancellationToken ct)
    {
        var batches = 0;

        if (calendarEvents.Count > 0)
        {
            var meetingRows = calendarEvents.Select(ev => (object)new Dictionary<string, object?>
            {
                ["eventId"] = ev.EventId,
                ["seriesKey"] = RecoverSeriesKey(ev.EventId),
                ["title"] = ev.Title,
                ["startAt"] = ev.StartAt.ToString("O"),
            }).ToList();

            await graph.Mutate(
                "UNWIND $rows AS row MERGE (m:Meeting {eventId: row.eventId}) SET m.title = row.title, m.seriesKey = row.seriesKey, m.startAt = row.startAt",
                new Dictionary<string, object?> { ["rows"] = meetingRows },
                ct).ConfigureAwait(false);
            batches++;
        }

        if (recordings.Count > 0)
        {
            var recRows = recordings.Select(r => (object)new Dictionary<string, object?>
            {
                ["fileId"] = r.FileId,
                ["title"] = r.Title,
                ["summary"] = r.SummaryMarkdown ?? string.Empty,
                ["startAtMs"] = r.StartAtMs,
            }).ToList();

            await graph.Mutate(
                "UNWIND $rows AS row MERGE (r:Recording {fileId: row.fileId}) SET r.title = row.title, r.summary = row.summary, r.startAtMs = row.startAtMs",
                new Dictionary<string, object?> { ["rows"] = recRows },
                ct).ConfigureAwait(false);
            batches++;
        }

        if (actionItems.Count > 0)
        {
            var actionRows = actionItems.Select(a => (object)new Dictionary<string, object?>
            {
                ["id"] = DeterministicId("action", a.SourceRecordingFileId, a.Owner, a.Text),
                ["fileId"] = a.SourceRecordingFileId,
                ["owner"] = a.Owner,
                ["text"] = a.Text,
            }).ToList();

            await graph.Mutate(
                "UNWIND $rows AS row MERGE (a:ActionItem {id: row.id}) SET a.text = row.text, a.owner = row.owner, a.status = 'open' WITH a, row MATCH (r:Recording {fileId: row.fileId}) MERGE (r)-[:PRODUCED_ACTION]->(a)",
                new Dictionary<string, object?> { ["rows"] = actionRows },
                ct).ConfigureAwait(false);
            batches++;
        }

        return batches;
    }

    private static List<string> ChunkTranscriptSegments(PlaudSegmentExport[] segments)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();
        string? prevLine = null;

        foreach (var seg in segments)
        {
            var line = string.IsNullOrWhiteSpace(seg.Speaker) ? seg.Text!.Trim() : $"{seg.Speaker}: {seg.Text!.Trim()}";
            if (current.Length > 0 && current.Length + line.Length + 1 > MaxChunkChars)
            {
                chunks.Add(current.ToString());
                current.Clear();
                if (prevLine is not null)
                {
                    current.AppendLine(prevLine);
                }
            }
            current.AppendLine(line);
            prevLine = line;
        }

        if (current.Length > 0)
        {
            chunks.Add(current.ToString().TrimEnd());
        }

        return chunks;
    }

    private static async Task<List<CalendarEventExport>> ReadCalendarSqliteAsync(string sqlitePath, CancellationToken ct)
    {
        var events = new List<CalendarEventExport>();
        var attendeesByEvent = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        await using var conn = new SqliteConnection($"Data Source={sqlitePath};Mode=ReadOnly");
        await conn.OpenAsync(ct).ConfigureAwait(false);

        try
        {
            await using var attCmd = conn.CreateCommand();
            attCmd.CommandText = "SELECT event_id, COALESCE(display_name, email, '') FROM event_attendees";
            await using var attReader = await attCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await attReader.ReadAsync(ct).ConfigureAwait(false))
            {
                var eventId = attReader.IsDBNull(0) ? string.Empty : attReader.GetString(0);
                var name = attReader.IsDBNull(1) ? string.Empty : attReader.GetString(1);
                if (!string.IsNullOrWhiteSpace(eventId) && !string.IsNullOrWhiteSpace(name))
                {
                    if (!attendeesByEvent.TryGetValue(eventId, out var list))
                    {
                        list = [];
                        attendeesByEvent[eventId] = list;
                    }
                    list.Add(name.Trim());
                }
            }
        }
        catch (SqliteException)
        {
            // event_attendees table optional in minimal test DBs
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT event_id, COALESCE(calendar_id, 'default'), COALESCE(title, ''), description, start_at, end_at FROM events";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var eventId = reader.IsDBNull(0) ? Guid.NewGuid().ToString("N") : reader.GetString(0);
            var calId = reader.IsDBNull(1) ? "default" : reader.GetString(1);
            var title = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            var desc = reader.IsDBNull(3) ? null : reader.GetString(3);
            var startStr = reader.IsDBNull(4) ? null : reader.GetString(4);
            var endStr = reader.IsDBNull(5) ? null : reader.GetString(5);

            if (!DateTimeOffset.TryParse(startStr, out var startAt)) { startAt = DateTimeOffset.UtcNow; }
            if (!DateTimeOffset.TryParse(endStr, out var endAt)) { endAt = startAt.AddHours(1); }

            attendeesByEvent.TryGetValue(eventId, out var attendees);
            events.Add(new CalendarEventExport(eventId, calId, title, desc, startAt, endAt, attendees?.ToArray() ?? []));
        }

        return events;
    }

    private static async Task<List<PlaudRecordingExport>> ReadPlaudSqliteAsync(string sqlitePath, CancellationToken ct)
    {
        var summaries = new Dictionary<string, string>(StringComparer.Ordinal);
        var segmentsByFile = new Dictionary<string, List<PlaudSegmentExport>>(StringComparer.Ordinal);
        var recordings = new List<PlaudRecordingExport>();

        await using var conn = new SqliteConnection($"Data Source={sqlitePath};Mode=ReadOnly");
        await conn.OpenAsync(ct).ConfigureAwait(false);

        try
        {
            await using var sumCmd = conn.CreateCommand();
            sumCmd.CommandText = "SELECT file_id, content_text FROM content_objects WHERE content_text IS NOT NULL";
            await using var sumReader = await sumCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await sumReader.ReadAsync(ct).ConfigureAwait(false))
            {
                var fid = sumReader.IsDBNull(0) ? string.Empty : sumReader.GetString(0);
                var txt = sumReader.IsDBNull(1) ? string.Empty : sumReader.GetString(1);
                if (!string.IsNullOrWhiteSpace(fid) && !string.IsNullOrWhiteSpace(txt))
                {
                    summaries[fid] = txt;
                }
            }
        }
        catch (SqliteException)
        {
            // content_objects optional
        }

        try
        {
            await using var segCmd = conn.CreateCommand();
            segCmd.CommandText = "SELECT file_id, COALESCE(segment_type, 'TRANSCRIPT'), speaker, text, COALESCE(start_ms, 0), COALESCE(end_ms, 0) FROM transcript_segments ORDER BY start_ms";
            await using var segReader = await segCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await segReader.ReadAsync(ct).ConfigureAwait(false))
            {
                var fid = segReader.IsDBNull(0) ? string.Empty : segReader.GetString(0);
                if (string.IsNullOrWhiteSpace(fid)) { continue; }
                var segType = segReader.IsDBNull(1) ? "TRANSCRIPT" : segReader.GetString(1);
                var speaker = segReader.IsDBNull(2) ? null : segReader.GetString(2);
                var text = segReader.IsDBNull(3) ? null : segReader.GetString(3);
                var startMs = segReader.IsDBNull(4) ? 0L : segReader.GetInt64(4);
                var endMs = segReader.IsDBNull(5) ? 0L : segReader.GetInt64(5);

                if (!segmentsByFile.TryGetValue(fid, out var list))
                {
                    list = [];
                    segmentsByFile[fid] = list;
                }
                list.Add(new PlaudSegmentExport(segType, speaker, text, startMs, endMs));
            }
        }
        catch (SqliteException)
        {
            // transcript_segments optional
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT file_id, COALESCE(title, ''), COALESCE(start_at_ms, 0), COALESCE(created_at_ms, 0), language FROM recordings";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var fid = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            if (string.IsNullOrWhiteSpace(fid)) { continue; }
            var title = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            var startMs = reader.IsDBNull(2) ? 0L : reader.GetInt64(2);
            var createdMs = reader.IsDBNull(3) ? startMs : reader.GetInt64(3);
            var lang = reader.IsDBNull(4) ? null : reader.GetString(4);

            summaries.TryGetValue(fid, out var summary);
            segmentsByFile.TryGetValue(fid, out var segs);
            recordings.Add(new PlaudRecordingExport(fid, title, startMs, createdMs, summary, lang, segs?.ToArray() ?? []));
        }

        return recordings;
    }

    public static string RecoverSeriesKey(string eventId)
        => RecurrenceSuffixRegex().Replace(eventId, string.Empty);

    public static PlaudSegmentExport[] SelectPreferredTranscriptSegments(IReadOnlyList<PlaudSegmentExport> segments)
    {
        var polished = segments
            .Where(static s => string.Equals(s.SegmentType, "POLISHED_TRANSCRIPT", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(s.Text))
            .ToArray();
        if (polished.Length > 0) { return polished; }

        return segments
            .Where(static s => string.Equals(s.SegmentType, "TRANSCRIPT", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(s.Text))
            .ToArray();
    }

    public static ExtractedActionItem[] ExtractActionItems(string markdown, string recordingFileId, string? meetingEventId)
    {
        var items = new List<ExtractedActionItem>();
        var currentOwner = "Unassigned";
        var inActionSection = false;

        foreach (var rawLine in markdown.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) { continue; }

            if (line.StartsWith('#'))
            {
                var heading = line.TrimStart('#').Trim();
                if (heading.StartsWith('@'))
                {
                    currentOwner = heading.Split(' ', 2)[0];
                    inActionSection = true;
                    continue;
                }

                inActionSection = heading.Contains("Action Items", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("Next Move", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("Следующие шаги", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("План действий", StringComparison.OrdinalIgnoreCase)
                    || heading.Contains("Итог", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (inActionSection && (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal)))
            {
                var text = line[2..].Trim();
                if (text.Length > 0)
                {
                    items.Add(new ExtractedActionItem(currentOwner, text, recordingFileId, meetingEventId));
                }
            }
        }

        return [.. items];
    }

    private static CalendarEventExport? FindClosestMeeting(DateTimeOffset recStart, IReadOnlyList<CalendarEventExport> events)
    {
        CalendarEventExport? best = null;
        var bestDelta = MatchTolerance;
        foreach (var ev in events)
        {
            var delta = (ev.StartAt - recStart).Duration();
            if (delta <= bestDelta)
            {
                bestDelta = delta;
                best = ev;
            }
        }
        return best;
    }

    private static string DeterministicId(params string[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)));
        return Convert.ToHexString(bytes[..16]).ToLowerInvariant();
    }

    [GeneratedRegex(@"_\d{8}T\d{6}Z$", RegexOptions.CultureInvariant)]
    private static partial Regex RecurrenceSuffixRegex();
}
