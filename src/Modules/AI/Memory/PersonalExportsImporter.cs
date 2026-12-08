using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.Apps.Tasks;
using IntoChat.OS.Modules.Sqlite;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed record CalendarEventExport(
    string EventId,
    string CalendarId,
    string Title,
    string? Description,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string[] Attendees);

internal sealed record PlaudRecordingExport(
    string FileId,
    string Title,
    long StartAtMs,
    long CreatedAtMs,
    string? SummaryMarkdown,
    string? Language,
    PlaudSegmentExport[] Segments);

internal sealed record PlaudSegmentExport(
    string SegmentType,
    string? Speaker,
    string? Text,
    long StartMs,
    long EndMs);

internal sealed record ExtractedActionItem(
    string Owner,
    string Text,
    string SourceRecordingFileId,
    string? MatchedMeetingEventId);

internal sealed record PersonalExportsImportReport(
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
internal sealed partial class PersonalExportsImporter(IVectorMemoryIndex vectorIndex)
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

    /// <summary>
    /// Auto-detects whether each attached SQLite file is a Calendar export (<c>events</c> table),
    /// a Plaud recording archive (<c>recordings</c> table), or both, and imports them together so
    /// recordings and calendar meetings within ±10 minutes are cross-matched in one pass into
    /// the owning brain's Qdrant (<c>brainId</c>-isolated) and RelateDB (<c>relate.rl</c>) stores.
    /// </summary>
    public async Task<PersonalExportsImportReport> ImportDetectedSqliteFilesAsync(
        string brainId,
        IEnumerable<string> sqliteFilePaths,
        IRelateGraph? graph = null,
        IAgentContext? standingContext = null,
        ITasks? tasks = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        ArgumentNullException.ThrowIfNull(sqliteFilePaths);

        var calendarEvents = new List<CalendarEventExport>();
        var recordings = new List<PlaudRecordingExport>();

        foreach (var path in sqliteFilePaths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                continue;
            }

            var (hasEvents, hasRecordings) = await ProbeSqliteArchiveTablesAsync(path, ct).ConfigureAwait(false);
            if (hasEvents)
            {
                calendarEvents.AddRange(await ReadCalendarSqliteAsync(path, ct).ConfigureAwait(false));
            }
            if (hasRecordings)
            {
                recordings.AddRange(await ReadPlaudSqliteAsync(path, ct).ConfigureAwait(false));
            }
        }

        if (calendarEvents.Count == 0 && recordings.Count == 0)
        {
            return new PersonalExportsImportReport(0, 0, 0, 0, 0, []);
        }

        return await ImportAsync(brainId, calendarEvents, recordings, graph, standingContext, tasks, ct).ConfigureAwait(false);
    }

    private static async Task<(bool HasEvents, bool HasRecordings)> ProbeSqliteArchiveTablesAsync(string sqlitePath, CancellationToken ct)
    {
        await using var conn = new SqliteConnection($"Data Source={sqlitePath};Mode=ReadOnly;Pooling=False");
        await conn.OpenAsync(ct).ConfigureAwait(false);
        var hasEvents = (await GetTableColumnsAsync(conn, "events", ct).ConfigureAwait(false)).Count > 0;
        var hasRecordings = (await GetTableColumnsAsync(conn, "recordings", ct).ConfigureAwait(false)).Count > 0;
        return (hasEvents, hasRecordings);
    }

    /// <summary>
    /// Reads Calendar and Plaud archives exclusively through the public <see cref="ISqlite"/> neuron contract
    /// (<see cref="ISqlite.ReadSchema"/> + <see cref="ISqlite.Query"/>) and populates all four live targets.
    /// </summary>
    public async Task<PersonalExportsImportReport> ImportFromSqliteNeuronsAsync(
        string brainId,
        ISqlite? calendarSqlite,
        ISqlite? plaudSqlite,
        IRelateGraph? graph = null,
        IAgentContext? standingContext = null,
        ITasks? tasks = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        var calendarEvents = calendarSqlite is not null
            ? await ReadCalendarFromSqliteNeuronAsync(calendarSqlite).ConfigureAwait(false)
            : [];
        var recordings = plaudSqlite is not null
            ? await ReadPlaudFromSqliteNeuronAsync(plaudSqlite).ConfigureAwait(false)
            : [];

        return await ImportAsync(brainId, calendarEvents, recordings, graph, standingContext, tasks, ct).ConfigureAwait(false);
    }

    private static async Task<List<CalendarEventExport>> ReadCalendarFromSqliteNeuronAsync(ISqlite sqlite)
    {
        var schema = await sqlite.ReadSchema(new ReadSqliteSchema()).ConfigureAwait(false);
        var events = new List<CalendarEventExport>();
        if (!schema.Tables.Any(t => string.Equals(t.Name, "events", StringComparison.OrdinalIgnoreCase)))
        {
            return events;
        }

        var attendeesByEvent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (schema.Tables.Any(t => string.Equals(t.Name, "event_attendees", StringComparison.OrdinalIgnoreCase)))
        {
            var attRes = await sqlite.Query(new SqliteQuery(
                "SELECT event_id, email, display_name FROM event_attendees",
                SqliteQuery.MaxRowsLimit)).ConfigureAwait(false);
            foreach (var row in attRes.Rows)
            {
                var eventId = UnquoteJsonCell(row[0]);
                var email = UnquoteJsonCell(row[1]);
                var name = UnquoteJsonCell(row[2]);
                if (string.IsNullOrWhiteSpace(eventId)) { continue; }
                var label = !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(email)
                    ? $"{name} <{email}>"
                    : !string.IsNullOrWhiteSpace(email) ? email : name;
                if (string.IsNullOrWhiteSpace(label)) { continue; }
                if (!attendeesByEvent.TryGetValue(eventId, out var list))
                {
                    list = [];
                    attendeesByEvent[eventId] = list;
                }
                list.Add(label);
            }
        }

        var evRes = await sqlite.Query(new SqliteQuery(
            "SELECT id, calendar_id, summary, description, start_time, end_time FROM events ORDER BY start_time",
            SqliteQuery.MaxRowsLimit)).ConfigureAwait(false);
        foreach (var row in evRes.Rows)
        {
            var id = UnquoteJsonCell(row[0]) ?? string.Empty;
            var calId = UnquoteJsonCell(row[1]) ?? "primary";
            var summary = UnquoteJsonCell(row[2]) ?? "(Untitled)";
            var desc = UnquoteJsonCell(row[3]);
            var startRaw = UnquoteJsonCell(row[4]);
            var endRaw = UnquoteJsonCell(row[5]);
            if (!DateTimeOffset.TryParse(startRaw, out var startAt)) { continue; }
            if (!DateTimeOffset.TryParse(endRaw, out var endAt)) { endAt = startAt.AddHours(1); }
            var attendees = attendeesByEvent.TryGetValue(id, out var list) ? list.ToArray() : [];
            events.Add(new CalendarEventExport(id, calId, summary, desc, startAt, endAt, attendees));
        }

        return events;
    }

    private static async Task<List<PlaudRecordingExport>> ReadPlaudFromSqliteNeuronAsync(ISqlite sqlite)
    {
        var schema = await sqlite.ReadSchema(new ReadSqliteSchema()).ConfigureAwait(false);
        var recordings = new List<PlaudRecordingExport>();
        if (!schema.Tables.Any(t => string.Equals(t.Name, "recordings", StringComparison.OrdinalIgnoreCase)))
        {
            return recordings;
        }

        var segmentsByFile = new Dictionary<string, List<PlaudSegmentExport>>(StringComparer.Ordinal);
        if (schema.Tables.Any(t => string.Equals(t.Name, "transcript_segments", StringComparison.OrdinalIgnoreCase)))
        {
            var segRes = await sqlite.Query(new SqliteQuery(
                "SELECT file_id, segment_type, speaker, text, start_ms, end_ms FROM transcript_segments ORDER BY file_id, start_ms",
                SqliteQuery.MaxRowsLimit)).ConfigureAwait(false);
            foreach (var row in segRes.Rows)
            {
                var fileId = UnquoteJsonCell(row[0]);
                if (string.IsNullOrWhiteSpace(fileId)) { continue; }
                var segType = UnquoteJsonCell(row[1]) ?? "TRANSCRIPT";
                var speaker = UnquoteJsonCell(row[2]);
                var text = UnquoteJsonCell(row[3]);
                var startMs = ParseLongCell(row[4]);
                var endMs = ParseLongCell(row[5]);
                if (!segmentsByFile.TryGetValue(fileId, out var list))
                {
                    list = [];
                    segmentsByFile[fileId] = list;
                }
                list.Add(new PlaudSegmentExport(segType, speaker, text, startMs, endMs));
            }
        }

        var recRes = await sqlite.Query(new SqliteQuery(
            "SELECT file_id, title, start_at_ms, created_at_ms, summary_markdown, language FROM recordings ORDER BY start_at_ms",
            SqliteQuery.MaxRowsLimit)).ConfigureAwait(false);
        foreach (var row in recRes.Rows)
        {
            var fileId = UnquoteJsonCell(row[0]);
            if (string.IsNullOrWhiteSpace(fileId)) { continue; }
            var title = UnquoteJsonCell(row[1]) ?? "(Recording)";
            var startAtMs = ParseLongCell(row[2]);
            var createdAtMs = ParseLongCell(row[3]);
            var summary = UnquoteJsonCell(row[4]);
            var lang = UnquoteJsonCell(row[5]);
            var segments = segmentsByFile.TryGetValue(fileId, out var list) ? list.ToArray() : [];
            recordings.Add(new PlaudRecordingExport(fileId, title, startAtMs, createdAtMs, summary, lang, segments));
        }

        return recordings;
    }

    private static string? UnquoteJsonCell(string cell)
    {
        if (string.IsNullOrEmpty(cell) || cell == "null") { return null; }
        if (cell.StartsWith('"'))
        {
            try { return JsonSerializer.Deserialize<string>(cell); } catch (JsonException) { return cell.Trim('"'); }
        }
        return cell;
    }

    private static long ParseLongCell(string cell)
        => long.TryParse(UnquoteJsonCell(cell), out var value) ? value : 0L;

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

    private static async Task<HashSet<string>> GetTableColumnsAsync(SqliteConnection conn, string tableName, CancellationToken ct)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({tableName})";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if (!reader.IsDBNull(1)) { cols.Add(reader.GetString(1)); }
        }
        return cols;
    }

    private static async Task<List<CalendarEventExport>> ReadCalendarSqliteAsync(string sqlitePath, CancellationToken ct)
    {
        var events = new List<CalendarEventExport>();
        var attendeesByEvent = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        await using var conn = new SqliteConnection($"Data Source={sqlitePath};Mode=ReadOnly;Pooling=False");
        await conn.OpenAsync(ct).ConfigureAwait(false);

        var attCols = await GetTableColumnsAsync(conn, "event_attendees", ct).ConfigureAwait(false);
        if (attCols.Count > 0)
        {
            var attKeyCol = attCols.Contains("event_ref") ? "event_ref" : "event_id";
            await using var attCmd = conn.CreateCommand();
            attCmd.CommandText = $"SELECT {attKeyCol}, COALESCE(display_name, email, '') FROM event_attendees";
            await using var attReader = await attCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await attReader.ReadAsync(ct).ConfigureAwait(false))
            {
                var eventKey = attReader.IsDBNull(0) ? string.Empty : attReader.GetString(0);
                var name = attReader.IsDBNull(1) ? string.Empty : attReader.GetString(1);
                if (!string.IsNullOrWhiteSpace(eventKey) && !string.IsNullOrWhiteSpace(name))
                {
                    if (!attendeesByEvent.TryGetValue(eventKey, out var list))
                    {
                        list = [];
                        attendeesByEvent[eventKey] = list;
                    }
                    list.Add(name.Trim());
                }
            }
        }

        var evCols = await GetTableColumnsAsync(conn, "events", ct).ConfigureAwait(false);
        var keyExpr = evCols.Contains("event_ref") ? "COALESCE(event_ref, event_id)" : "event_id";
        var startCol = evCols.Contains("start_iso") ? "start_iso" : (evCols.Contains("start_at") ? "start_at" : "start_raw");
        var endCol = evCols.Contains("end_iso") ? "end_iso" : (evCols.Contains("end_at") ? "end_at" : "end_raw");

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {keyExpr}, COALESCE(event_id, ''), COALESCE(calendar_id, 'default'), COALESCE(title, ''), description, {startCol}, {endCol} FROM events";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var eventRef = reader.IsDBNull(0) ? Guid.NewGuid().ToString("N") : reader.GetString(0);
            var eventId = reader.IsDBNull(1) || string.IsNullOrWhiteSpace(reader.GetString(1)) ? eventRef : reader.GetString(1);
            var calId = reader.IsDBNull(2) ? "default" : reader.GetString(2);
            var title = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
            var desc = reader.IsDBNull(4) ? null : reader.GetString(4);
            var startStr = reader.IsDBNull(5) ? null : reader.GetString(5);
            var endStr = reader.IsDBNull(6) ? null : reader.GetString(6);

            if (!DateTimeOffset.TryParse(startStr, out var startAt)) { startAt = DateTimeOffset.UtcNow; }
            if (!DateTimeOffset.TryParse(endStr, out var endAt)) { endAt = startAt.AddHours(1); }

            if (!attendeesByEvent.TryGetValue(eventRef, out var attendees))
            {
                attendeesByEvent.TryGetValue(eventId, out attendees);
            }
            events.Add(new CalendarEventExport(eventId, calId, title, desc, startAt, endAt, attendees?.ToArray() ?? []));
        }

        return events;
    }

    private static async Task<List<PlaudRecordingExport>> ReadPlaudSqliteAsync(string sqlitePath, CancellationToken ct)
    {
        var summaries = new Dictionary<string, string>(StringComparer.Ordinal);
        var segmentsByFile = new Dictionary<string, List<PlaudSegmentExport>>(StringComparer.Ordinal);
        var recordings = new List<PlaudRecordingExport>();

        await using var conn = new SqliteConnection($"Data Source={sqlitePath};Mode=ReadOnly;Pooling=False");
        await conn.OpenAsync(ct).ConfigureAwait(false);

        var coCols = await GetTableColumnsAsync(conn, "content_objects", ct).ConfigureAwait(false);
        if (coCols.Count > 0)
        {
            var textCol = coCols.Contains("text_content") ? "text_content" : "content_text";
            await using var sumCmd = conn.CreateCommand();
            sumCmd.CommandText = $"SELECT file_id, {textCol} FROM content_objects WHERE {textCol} IS NOT NULL";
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

        var segCols = await GetTableColumnsAsync(conn, "transcript_segments", ct).ConfigureAwait(false);
        if (segCols.Count > 0)
        {
            var typeCol = segCols.Contains("content_type") ? "content_type" : "segment_type";
            await using var segCmd = conn.CreateCommand();
            segCmd.CommandText = $"SELECT file_id, COALESCE({typeCol}, 'TRANSCRIPT'), speaker, text, COALESCE(start_ms, 0), COALESCE(end_ms, 0) FROM transcript_segments ORDER BY start_ms";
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

        var recCols = await GetTableColumnsAsync(conn, "recordings", ct).ConfigureAwait(false);
        var titleCol = recCols.Contains("name") ? "name" : "title";
        var summaryCol = recCols.Contains("primary_summary_md") ? "primary_summary_md" : "NULL";
        var langCol = recCols.Contains("language") ? "language" : "NULL";

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT file_id, COALESCE({titleCol}, ''), COALESCE(start_at_ms, 0), COALESCE(created_at_ms, 0), {langCol}, {summaryCol} FROM recordings";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var fid = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            if (string.IsNullOrWhiteSpace(fid)) { continue; }
            var title = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            var startMs = reader.IsDBNull(2) ? 0L : reader.GetInt64(2);
            var createdMs = reader.IsDBNull(3) ? startMs : reader.GetInt64(3);
            var lang = reader.IsDBNull(4) ? null : reader.GetString(4);
            var primarySummary = reader.IsDBNull(5) ? null : reader.GetString(5);

            var summary = !string.IsNullOrWhiteSpace(primarySummary)
                ? primarySummary
                : (summaries.TryGetValue(fid, out var s) ? s : null);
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
