using System.Globalization;
using DigitalBrain.Access;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed record TableSchema(IReadOnlyDictionary<string, IReadOnlySet<string>> Columns)
{
    public bool HasTable(string table) => Columns.ContainsKey(table);

    public IReadOnlySet<string> ColumnsOf(string table)
        => Columns.TryGetValue(table, out var cols) ? cols : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public string SelectOrNull(string table, params string[] aliases)
    {
        var cols = ColumnsOf(table);
        var present = aliases.Where(cols.Contains).ToArray();
        return present.Length switch
        {
            0 => "NULL",
            1 => present[0],
            _ => $"COALESCE({string.Join(", ", present)})",
        };
    }

    public string SelectOrEmpty(string table, params string[] aliases)
    {
        var expr = SelectOrNull(table, aliases);
        return expr == "NULL" ? "''" : $"COALESCE({expr}, '')";
    }
}

/// <summary>
/// Bounded read-only SQLite query port over a brain-owned attachment.
/// Backed directly by <see cref="FileAttachmentStore"/> in-process (zero 5,000-row <see cref="IAttachments.MaxRows"/> cap
/// on large attendee or 90k+ Plaud segment tables), falling back to <see cref="IAttachments"/> when no local file store is bound.
/// </summary>
internal interface ISqliteArchiveReader
{
    Task<TableSchema> InspectSchemaAsync(CancellationToken ct);
    Task<string?[][]> QueryAsync(string sql, string?[] parameters, int maxRows, CancellationToken ct);
}

internal sealed class DirectSqliteArchiveReader(string dbPath) : ISqliteArchiveReader
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = dbPath,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false,
    }.ToString();

    public async Task<TableSchema> InspectSchemaAsync(CancellationToken ct)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);

        var tables = new List<string>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                if (!reader.IsDBNull(0) && reader.GetString(0) is { Length: > 0 } name
                    && name.All(static ch => char.IsLetterOrDigit(ch) || ch == '_'))
                {
                    tables.Add(name);
                }
            }
        }

        var map = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in tables)
        {
            var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT name FROM pragma_table_info('{table}')";
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                if (!reader.IsDBNull(0) && reader.GetString(0) is { Length: > 0 } col)
                {
                    cols.Add(col);
                }
            }
            map[table] = cols;
        }

        return new TableSchema(map);
    }

    public async Task<string?[][]> QueryAsync(string sql, string?[] parameters, int maxRows, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 60;
        for (var i = 0; i < parameters.Length; i++)
        {
            cmd.Parameters.AddWithValue($"@p{i}", (object?)parameters[i] ?? DBNull.Value);
        }

        var rows = new List<string?[]>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (rows.Count < maxRows && await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var row = new string?[reader.FieldCount];
            for (var c = 0; c < row.Length; c++)
            {
                row[c] = reader.IsDBNull(c) ? null : Convert.ToString(reader.GetValue(c), CultureInfo.InvariantCulture);
            }
            rows.Add(row);
        }

        return [.. rows];
    }
}

internal sealed class NeuronAttachmentsArchiveReader(IAttachments attachments, string attachmentId) : ISqliteArchiveReader
{
    public async Task<TableSchema> InspectSchemaAsync(CancellationToken ct)
    {
        var tables = await attachments.Tables(attachmentId, ct).ConfigureAwait(true);
        var map = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in tables)
        {
            if (string.IsNullOrWhiteSpace(table) || !table.All(static ch => char.IsLetterOrDigit(ch) || ch == '_'))
            {
                continue;
            }
            var cols = await attachments.Columns(attachmentId, table, ct).ConfigureAwait(true);
            map[table] = cols.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        return new TableSchema(map);
    }

    public Task<string?[][]> QueryAsync(string sql, string?[] parameters, int maxRows, CancellationToken ct)
        => attachments.Query(attachmentId, sql, parameters, Math.Clamp(maxRows, 1, IAttachments.MaxRows), ct);
}

internal sealed record MemoryArchivePage(
    long NextCursor,
    int SourceRowCount,
    bool HasMore,
    MemoryBatchItem[] Items,
    MemoryEntity[] Entities,
    MemoryLink[] Links);

/// <summary>
/// Pure DDD Archive Source port: inspects a SQLite schema, counts importable rows, and projects one cursor-bounded page
/// of domain <see cref="MemoryBatchItem"/> aggregates + <see cref="MemoryEntity"/>/<see cref="MemoryLink"/> graph mutations.
/// </summary>
internal interface IMemoryArchiveSource
{
    string Id { get; }
    string Noun { get; }
    string DefaultOwnerId { get; }
    int PageSize { get; }
    bool CanImport(TableSchema schema);
    Task<int> CountAsync(ISqliteArchiveReader sql, TableSchema schema, CancellationToken ct);
    Task PrepareAsync(IRelateGraph? graph, CancellationToken ct) => Task.CompletedTask;
    Task<MemoryArchivePage> ReadPageAsync(
        ISqliteArchiveReader sql,
        TableSchema schema,
        IRelateGraph? graph,
        long afterCursor,
        CancellationToken ct);
}

internal sealed class CalendarArchiveSource : IMemoryArchiveSource
{
    public const int DefaultPageSize = 64;

    public string Id => ISqliteImporters.CalendarId;
    public string Noun => "meetings";
    public string DefaultOwnerId => "ino/ino-memory-import";
    public int PageSize => DefaultPageSize;

    public bool CanImport(TableSchema schema)
    {
        if (!schema.HasTable("events")) { return false; }
        var cols = schema.ColumnsOf("events");
        return (cols.Contains("event_ref") || cols.Contains("event_id") || cols.Contains("id"))
            && (cols.Contains("start_ms") || cols.Contains("start_time_ms") || cols.Contains("start_at_ms"));
    }

    public async Task<int> CountAsync(ISqliteArchiveReader sql, TableSchema schema, CancellationToken ct)
    {
        var statusFilter = StatusFilter(schema);
        var res = await sql.QueryAsync($"SELECT COUNT(*) FROM events WHERE 1=1 {statusFilter}", [], 1, ct).ConfigureAwait(true);
        return (int)MemoryArchiveProjections.ParseLong(res.FirstOrDefault()?.FirstOrDefault());
    }

    public async Task PrepareAsync(IRelateGraph? graph, CancellationToken ct)
    {
        if (graph is null) { return; }
        try
        {
            await graph.Mutate("MATCH (m:Meeting) WHERE m.seriesKey IS NOT NULL AND NOT (m)--() DETACH DELETE m", ct: ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceWarning($"CalendarArchiveSource cleanup skipped: {ex.Message}");
        }
    }

    public async Task<MemoryArchivePage> ReadPageAsync(
        ISqliteArchiveReader sql,
        TableSchema schema,
        IRelateGraph? graph,
        long afterCursor,
        CancellationToken ct)
    {
        _ = graph;
        var idExpr = schema.SelectOrNull("events", "event_ref", "event_id", "id");
        var titleExpr = schema.SelectOrEmpty("events", "title", "summary", "name");
        var descExpr = schema.SelectOrNull("events", "description", "notes");
        var startExpr = schema.SelectOrNull("events", "start_ms", "start_time_ms", "start_at_ms");
        var endExpr = schema.SelectOrNull("events", "end_ms", "end_time_ms", "end_at_ms");
        var attendeesExpr = schema.SelectOrNull("events", "attendees_emails", "attendees");
        var optionalCols = string.Join(", ",
            schema.SelectOrNull("events", "organizer_email", "organizer"),
            schema.SelectOrNull("events", "recurring_event_id", "series_id"),
            schema.SelectOrNull("events", "recurring"),
            schema.SelectOrNull("events", "calendar_id"),
            schema.SelectOrNull("events", "calendar_name"));
        var statusFilter = StatusFilter(schema);

        var rows = await sql.QueryAsync(
            $"SELECT rowid, {idExpr}, {titleExpr}, {descExpr}, {startExpr}, {endExpr}, {attendeesExpr}, {optionalCols} FROM events WHERE rowid > @p0 {statusFilter} ORDER BY rowid LIMIT @p1",
            [Num(afterCursor), Num(DefaultPageSize)],
            DefaultPageSize,
            ct).ConfigureAwait(true);
        if (rows.Length == 0)
        {
            return new MemoryArchivePage(afterCursor, 0, HasMore: false, [], [], []);
        }

        string?[][]? attendeeRows = null;
        if (schema.HasTable("event_attendees"))
        {
            var eventRefs = rows.Select(static r => r[1]).Where(static id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToArray();
            if (eventRefs.Length > 0)
            {
                var ph = string.Join(",", Enumerable.Range(0, eventRefs.Length).Select(static i => $"@p{i}"));
                var attRef = schema.SelectOrNull("event_attendees", "event_ref", "event_id");
                var attEmail = schema.SelectOrNull("event_attendees", "email");
                var attName = schema.SelectOrNull("event_attendees", "display_name", "name");
                var attOrg = schema.SelectOrNull("event_attendees", "organizer");
                var attStatusFilter = schema.ColumnsOf("event_attendees").Contains("response_status")
                    ? "AND COALESCE(response_status, 'accepted') != 'declined'"
                    : "";
                attendeeRows = await sql.QueryAsync(
                    $"SELECT {attRef}, {attEmail}, {attName}, {attOrg} FROM event_attendees WHERE {attRef} IN ({ph}) {attStatusFilter}",
                    eventRefs!,
                    maxRows: 50_000,
                    ct).ConfigureAwait(true);
            }
        }

        var (notes, entities, links) = MemoryArchiveProjections.ProjectCalendarBatch(rows, attendeeRows);
        var items = notes.Select(static note =>
        {
            var eventRef = Facet(note, MemoryFacets.MeetingEventRef) ?? note.Id;
            var participants = SplitList(Facet(note, MemoryFacets.Participants));
            return new MemoryBatchItem(
                $"cal:{eventRef}",
                new MemoryEntryWrite(
                    Kind: MemoryEntryKind.CalendarMeeting,
                    Trust: MemoryTrustLevel.ImportedHistory,
                    Title: note.Title,
                    Summary: note.Text,
                    OccurredAt: note.OccurredAt ?? DateTimeOffset.UtcNow,
                    SourceRef: eventRef,
                    MeetingEventRef: eventRef,
                    Participants: participants));
        }).ToArray();

        var nextCursor = MemoryArchiveProjections.ParseLong(rows[^1][0]);
        return new MemoryArchivePage(
            NextCursor: nextCursor,
            SourceRowCount: rows.Length,
            HasMore: rows.Length == DefaultPageSize,
            Items: items,
            Entities: entities,
            Links: links);
    }

    private static string StatusFilter(TableSchema schema)
        => schema.ColumnsOf("events").Contains("status") ? "AND COALESCE(status, 'confirmed') != 'cancelled'" : "";

    private static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);

    private static string? Facet(MemoryWriteNote note, string key)
        => note.Facets is not null && note.Facets.TryGetValue(key, out var val) ? val : null;

    private static string[]? SplitList(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? null : raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

internal sealed class PlaudArchiveSource : IMemoryArchiveSource
{
    public const int DefaultPageSize = 12;
    private const long Window = 10 * 60 * 1000;

    public string Id => ISqliteImporters.PlaudId;
    public string Noun => "recordings";
    public string DefaultOwnerId => "ino/ino-memory-import";
    public int PageSize => DefaultPageSize;

    public bool CanImport(TableSchema schema)
    {
        if (!schema.HasTable("recordings")) { return false; }
        var cols = schema.ColumnsOf("recordings");
        return (cols.Contains("file_id") || cols.Contains("id"))
            && (cols.Contains("transcript_text") || cols.Contains("polished_transcript_text") || cols.Contains("primary_summary_md") || cols.Contains("summary"));
    }

    public async Task<int> CountAsync(ISqliteArchiveReader sql, TableSchema schema, CancellationToken ct)
    {
        var res = await sql.QueryAsync("SELECT COUNT(*) FROM recordings", [], 1, ct).ConfigureAwait(true);
        return (int)MemoryArchiveProjections.ParseLong(res.FirstOrDefault()?.FirstOrDefault());
    }

    public async Task<MemoryArchivePage> ReadPageAsync(
        ISqliteArchiveReader sql,
        TableSchema schema,
        IRelateGraph? graph,
        long afterCursor,
        CancellationToken ct)
    {
        var hasSegments = schema.HasTable("transcript_segments");
        var hasContents = schema.HasTable("content_objects");

        var fileIdExpr = schema.SelectOrNull("recordings", "file_id", "id");
        var nameExpr = schema.SelectOrEmpty("recordings", "name", "title");
        var startExpr = schema.SelectOrNull("recordings", "start_at_ms", "start_ms", "created_at_ms");
        var summaryExpr = schema.SelectOrNull("recordings", "primary_summary_md", "summary");
        var recCols = schema.ColumnsOf("recordings");
        var transcriptExpr = recCols.Contains("polished_transcript_text") && recCols.Contains("transcript_text")
            ? "COALESCE(NULLIF(polished_transcript_text, ''), transcript_text)"
            : schema.SelectOrNull("recordings", "polished_transcript_text", "transcript_text", "transcript");
        var outlineExpr = schema.SelectOrNull("recordings", "outline_json");

        var rows = await sql.QueryAsync(
            $"SELECT rowid, {fileIdExpr}, {nameExpr}, {startExpr}, {summaryExpr}, {transcriptExpr}, {outlineExpr} FROM recordings WHERE rowid > @p0 ORDER BY rowid LIMIT @p1",
            [Num(afterCursor), Num(DefaultPageSize)],
            DefaultPageSize,
            ct).ConfigureAwait(true);
        if (rows.Length == 0)
        {
            return new MemoryArchivePage(afterCursor, 0, HasMore: false, [], [], []);
        }

        var fileIds = rows.Select(static r => r[1]).Where(static id => !string.IsNullOrWhiteSpace(id)).ToArray();
        var ph = string.Join(",", Enumerable.Range(0, fileIds.Length).Select(static i => $"@p{i}"));
        var segRows = hasSegments && fileIds.Length > 0
            ? await sql.QueryAsync(
                $"SELECT file_id, content_type, segment_index, speaker, text FROM transcript_segments WHERE file_id IN ({ph}) ORDER BY file_id, segment_index",
                fileIds!,
                maxRows: 100_000,
                ct).ConfigureAwait(true)
            : null;
        var contentRows = hasContents && fileIds.Length > 0
            ? await sql.QueryAsync(
                $"SELECT file_id, content_type, note_tab_name, text_content, items_json FROM content_objects WHERE file_id IN ({ph}) AND (text_content IS NOT NULL OR items_json IS NOT NULL)",
                fileIds!,
                maxRows: 4_096,
                ct).ConfigureAwait(true)
            : null;

        var starts = rows.Select(static r => MemoryArchiveProjections.ParseLong(r[3])).DefaultIfEmpty().ToArray();
        (long AtMs, string? EventId, string? Title)[] matches = [];
        if (graph is not null)
        {
            try
            {
                var meetings = await graph.QueryRead(
                    "MATCH (m:Meeting) WHERE m.startAtMs >= $lo AND m.startAtMs <= $hi RETURN m.eventId AS id, m.title AS title, m.startAtMs AS at",
                    new Dictionary<string, object?> { ["lo"] = starts.Min() - Window, ["hi"] = starts.Max() + Window },
                    500,
                    ct).ConfigureAwait(true);
                matches = (meetings.Succeeded ? meetings.Rows : [])
                    .Select(static m => (AtMs: MemoryArchiveProjections.ParseLong(m["at"]?.ToString()), EventId: m["id"]?.ToString(), Title: m["title"]?.ToString()))
                    .ToArray();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                System.Diagnostics.Trace.TraceWarning($"PlaudArchiveSource calendar correlation skipped: {ex.Message}");
            }
        }

        var (summaries, chunks, entities, links) = MemoryArchiveProjections.ProjectPlaudBatch(rows, matches, segRows, contentRows, Window);
        var batchItems = BuildPlaudMemoryBatch(rows, summaries, chunks, segRows, contentRows);

        var nextCursor = MemoryArchiveProjections.ParseLong(rows[^1][0]);
        return new MemoryArchivePage(
            NextCursor: nextCursor,
            SourceRowCount: rows.Length,
            HasMore: rows.Length == DefaultPageSize,
            Items: batchItems,
            Entities: entities,
            Links: links);
    }

    private static MemoryBatchItem[] BuildPlaudMemoryBatch(
        string?[][] rows,
        MemoryWriteNote[] summaries,
        MemoryWriteNote[] chunks,
        string?[][]? segRows,
        string?[][]? contentRows)
    {
        var summaryByFile = summaries
            .Where(static s => Facet(s, MemoryFacets.RecordingFileId) is not null)
            .GroupBy(static s => Facet(s, MemoryFacets.RecordingFileId)!, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.Ordinal);
        var chunksByFile = chunks
            .Where(static c => Facet(c, MemoryFacets.RecordingFileId) is not null)
            .GroupBy(static c => Facet(c, MemoryFacets.RecordingFileId)!, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);
        var segsByFile = (segRows ?? [])
            .Where(static s => s.Length >= 5 && !string.IsNullOrWhiteSpace(s[0]) && !string.IsNullOrWhiteSpace(s[4]))
            .GroupBy(static s => s[0]!, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);
        var contentsByFile = (contentRows ?? [])
            .Where(static c => c.Length >= 4 && !string.IsNullOrWhiteSpace(c[0]))
            .GroupBy(static c => c[0]!, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.ToArray(), StringComparer.Ordinal);

        var items = new List<MemoryBatchItem>(rows.Length);
        foreach (var r in rows)
        {
            if (r.Length < 6 || string.IsNullOrWhiteSpace(r[1])) { continue; }
            var fileId = r[1]!;
            var startMs = MemoryArchiveProjections.ParseLong(r[3]);
            var occurredAt = DateTimeOffset.FromUnixTimeMilliseconds(startMs);
            summaryByFile.TryGetValue(fileId, out var summaryNote);
            chunksByFile.TryGetValue(fileId, out var recChunks);

            var title = summaryNote?.Title
                ?? (!string.IsNullOrWhiteSpace(r[2]) ? r[2]!.Trim() : "(recording)");
            var summaryText = summaryNote?.Text
                ?? recChunks?.FirstOrDefault()?.Text
                ?? title;
            var meetingRef = summaryNote is not null
                ? Facet(summaryNote, MemoryFacets.MeetingEventRef)
                : (recChunks is { Length: > 0 } ? Facet(recChunks[0], MemoryFacets.MeetingEventRef) : null);
            var participantsRaw = summaryNote is not null
                ? Facet(summaryNote, MemoryFacets.Participants)
                : (recChunks is { Length: > 0 } ? Facet(recChunks[0], MemoryFacets.Participants) : null);
            var participants = string.IsNullOrWhiteSpace(participantsRaw)
                ? null
                : participantsRaw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var utterances = new List<MemoryUtterance>();
            if (segsByFile.TryGetValue(fileId, out var segs) && segs.Length > 0)
            {
                var hasPolished = segs.Any(static s => string.Equals(s[1], "POLISHED_TRANSCRIPT", StringComparison.OrdinalIgnoreCase));
                foreach (var s in segs.Where(s => !hasPolished || string.Equals(s[1], "POLISHED_TRANSCRIPT", StringComparison.OrdinalIgnoreCase)))
                {
                    var speaker = string.IsNullOrWhiteSpace(s[3]) ? "Speaker" : s[3]!.Trim();
                    var text = s[4]!.Trim();
                    if (utterances.Count > 0
                        && string.Equals(utterances[^1].SpeakerId, speaker, StringComparison.Ordinal)
                        && utterances[^1].Text.Length + 1 + text.Length <= 1_600)
                    {
                        var prev = utterances[^1];
                        utterances[^1] = prev with { Text = $"{prev.Text} {text}" };
                    }
                    else
                    {
                        utterances.Add(new MemoryUtterance(
                            TurnId: $"seg-{s[2]}",
                            SpeakerId: speaker,
                            SpeakerName: speaker,
                            IsOwner: false,
                            Text: text,
                            OccurredAt: occurredAt));
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(r[5]))
            {
                var lines = r[5]!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                for (var idx = 0; idx < lines.Length; idx++)
                {
                    utterances.Add(new MemoryUtterance($"line-{idx}", "Transcript", "Transcript", IsOwner: false, lines[idx], occurredAt));
                }
            }

            var actions = MemoryArchiveProjections.ExtractMarkdownOwnerAndTaskItems(r[4])
                .Select(static a => string.IsNullOrWhiteSpace(a.Assignee) ? a.Text : $"{a.Assignee}: {a.Text}")
                .ToArray();

            var fileTopics = new List<string>();
            if (r.Length > 6 && !string.IsNullOrWhiteSpace(r[6]))
            {
                ExtractOutlineTopicTitles(r[6]!, fileTopics);
            }
            if (contentsByFile.TryGetValue(fileId, out var fileContents))
            {
                foreach (var co in fileContents)
                {
                    if (co.Length > 4 && string.Equals(co[1], "OUTLINE", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(co[4]))
                    {
                        ExtractOutlineTopicTitles(co[4]!, fileTopics);
                    }
                }
            }

            items.Add(new MemoryBatchItem(
                $"plaud:{fileId}",
                new MemoryEntryWrite(
                    Kind: MemoryEntryKind.PlaudRecording,
                    Trust: MemoryTrustLevel.ImportedHistory,
                    Title: title,
                    Summary: summaryText,
                    OccurredAt: occurredAt,
                    SourceRef: fileId,
                    MeetingEventRef: meetingRef,
                    RecordingFileId: fileId,
                    Participants: participants,
                    ActionItems: actions,
                    Topics: [.. fileTopics.Take(12)],
                    Transcript: [.. utterances])));
        }

        return [.. items];
    }

    private static void ExtractOutlineTopicTitles(string json, List<string> target)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) { return; }
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == System.Text.Json.JsonValueKind.Object
                    && el.TryGetProperty("topic", out var topicProp)
                    && topicProp.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    var topic = topicProp.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(topic) && !target.Contains(topic, StringComparer.OrdinalIgnoreCase))
                    {
                        target.Add(topic);
                    }
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }
    }

    private static string? Facet(MemoryWriteNote note, string key)
        => note.Facets is not null && note.Facets.TryGetValue(key, out var val) ? val : null;

    private static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
}

[Neuron("ai.sqlite-importers")]
internal sealed class SqliteImportersNeuron(
    FileAttachmentStore? files = null,
    EdgeAuthority? edgeAuthority = null) : Neuron, ISqliteImporters
{
    static SqliteImportersNeuron()
    {
        DigitalBrain.Invocation.RuntimeProtocol.Register(WorkJsonContext.Default);
    }

    internal static readonly IMemoryArchiveSource[] Sources =
    [
        new CalendarArchiveSource(),
        new PlaudArchiveSource(),
    ];

    private IDisposable? EnterModuleScope()
        => edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    public async Task<ImportRecognition> Recognize(string attachmentId, string? expectedImporterId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);

        var reader = await ResolveReaderAsync(attachmentId, ct).ConfigureAwait(true);
        var schema = await reader.InspectSchemaAsync(ct).ConfigureAwait(true);
        var tables = schema.Columns.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();

        foreach (var source in Sources)
        {
            if (!string.IsNullOrWhiteSpace(expectedImporterId) && !string.Equals(source.Id, expectedImporterId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (source.CanImport(schema))
            {
                var total = await source.CountAsync(reader, schema, ct).ConfigureAwait(true);
                return new ImportRecognition(true, source.Id, total, tables, source.Noun);
            }
        }

        return new ImportRecognition(false, null, 0, tables);
    }

    public Task<SqliteImportStepResult> ImportPage(
        string attachmentId,
        string fileName,
        string importerId,
        string conversationKey,
        string? ownerScriptId = null,
        CancellationToken ct = default)
        => ExecutePageCoreAsync(attachmentId, fileName, importerId, conversationKey, ownerScriptId, ct);

    public async Task<int> Import(
        string attachmentId,
        string fileName,
        string importerId,
        string conversationKey,
        string? ownerScriptId = null,
        CancellationToken ct = default)
    {
        while (true)
        {
            var step = await ExecutePageCoreAsync(attachmentId, fileName, importerId, conversationKey, ownerScriptId, ct)
                .ConfigureAwait(true);
            if (!step.HasMore)
            {
                return step.Done;
            }

            await Task.Yield();
        }
    }

    private async Task<SqliteImportStepResult> ExecutePageCoreAsync(
        string attachmentId,
        string fileName,
        string importerId,
        string conversationKey,
        string? ownerScriptId,
        CancellationToken ct)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(importerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);

        var source = Sources.FirstOrDefault(i => string.Equals(i.Id, importerId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown SQLite importer '{importerId}'.", nameof(importerId));

        var reader = await ResolveReaderAsync(attachmentId, ct).ConfigureAwait(true);
        var schema = await reader.InspectSchemaAsync(ct).ConfigureAwait(true);
        if (!source.CanImport(schema))
        {
            throw new InvalidOperationException($"Attachment '{fileName}' does not match '{source.Id}' SQLite schema.");
        }

        using var moduleScope = EnterModuleScope();
        var chat = Brain.Get<IConversation>(conversationKey);
        var work = Brain.Get<IWork>();
        var memory = Brain.Get<IPersonalMemory>(IPersonalMemory.DefaultKey);
        var graph = Context.ClassOf(IRelateGraph.TypeName) is not null ? Brain.Get<IRelateGraph>() : null;
        var scriptOwner = string.IsNullOrWhiteSpace(ownerScriptId) ? source.DefaultOwnerId : ownerScriptId.Trim();
        var workId = WorkNeuron.IdOf(scriptOwner, attachmentId);

        WorkSnapshot? job = null;
        try
        {
            var total = await source.CountAsync(reader, schema, ct).ConfigureAwait(true);
            var existing = await work.Inspect(workId, ct).ConfigureAwait(true);
            if (existing is { Phase: "cancelled" })
            {
                return new SqliteImportStepResult(attachmentId, fileName, source.Id, conversationKey, scriptOwner, existing.Done, total, HasMore: false, Cancelled: true);
            }
            if (existing is { Phase: "completed" })
            {
                return new SqliteImportStepResult(attachmentId, fileName, source.Id, conversationKey, scriptOwner, existing.Done, total, HasMore: false);
            }

            job = await work.Begin(scriptOwner, attachmentId, fileName, total, conversationKey, ct).ConfigureAwait(true);
            if (string.Equals(job.Phase, "completed", StringComparison.Ordinal))
            {
                return new SqliteImportStepResult(attachmentId, fileName, source.Id, conversationKey, scriptOwner, job.Done, total, HasMore: false);
            }

            var (after, done) = job.Phase == "running" ? (job.Cursor, job.Done) : (0L, 0);
            if (done == 0 && after == 0)
            {
                await source.PrepareAsync(graph, ct).ConfigureAwait(true);
            }

            ct.ThrowIfCancellationRequested();
            var page = await source.ReadPageAsync(reader, schema, graph, after, ct).ConfigureAwait(true);

            // Re-check cancellation before writing/advancing in case the user hit Stop while ReadPageAsync ran.
            var latestBeforeSave = await work.Inspect(job.WorkId, ct).ConfigureAwait(true);
            if (latestBeforeSave is { Phase: "cancelled" })
            {
                await chat.PostReply("ino", $"Import of **{fileName}** cancelled at {done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                return new SqliteImportStepResult(attachmentId, fileName, source.Id, conversationKey, scriptOwner, done, total, HasMore: false, Cancelled: true);
            }

            if (page.SourceRowCount > 0)
            {
                if (page.Items.Length > 0)
                {
                    await SavePageWithinArgumentBudgetAsync(memory, page, ct).ConfigureAwait(true);
                }

                after = page.NextCursor;
                done += page.SourceRowCount;

                var latestBeforeAdvance = await work.Inspect(job.WorkId, ct).ConfigureAwait(true);
                if (latestBeforeAdvance is { Phase: "cancelled" })
                {
                    await chat.PostReply("ino", $"Import of **{fileName}** cancelled at {done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                    return new SqliteImportStepResult(attachmentId, fileName, source.Id, conversationKey, scriptOwner, done, total, HasMore: false, Cancelled: true);
                }

                await work.Advance(job.WorkId, done, after, ct).ConfigureAwait(true);
            }

            var hasMore = page.SourceRowCount > 0 && page.HasMore;
            if (hasMore)
            {
                var completedPages = Math.Max(1, done / Math.Max(1, source.PageSize));
                if (completedPages % 4 == 0 && total > source.PageSize)
                {
                    await chat.PostReply("ino", $"Progress importing **{fileName}**: {done}/{total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                }

                return new SqliteImportStepResult(attachmentId, fileName, source.Id, conversationKey, scriptOwner, done, total, HasMore: true);
            }

            await work.Complete(job.WorkId, ct).ConfigureAwait(true);
            await chat.PostReply("ino", $"Finished importing **{fileName}**: {done} {source.Noun} are now stored in durable memory grains and indexed.", ct: ct).ConfigureAwait(true);

            return new SqliteImportStepResult(attachmentId, fileName, source.Id, conversationKey, scriptOwner, done, total, HasMore: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            GetLogger().LogSwallowed(ex, $"SqliteImportersNeuron ({source.Id}) failed for {fileName}");
            if (job is not null)
            {
                var current = await work.Inspect(job.WorkId, ct).ConfigureAwait(true);
                if (current is { Phase: "cancelled" })
                {
                    await chat.PostReply("ino", $"Import of **{fileName}** cancelled at {job.Done}/{job.Total} {source.Noun}.", ct: ct).ConfigureAwait(true);
                    return new SqliteImportStepResult(attachmentId, fileName, source.Id, conversationKey, scriptOwner, job.Done, job.Total, HasMore: false, Cancelled: true);
                }

                await work.Fail(job.WorkId, ex.Message, ct).ConfigureAwait(true);
            }
            await chat.PostReply("ino", $"Import of **{fileName}** stopped: {ex.Message}", ct: ct).ConfigureAwait(true);
            throw;
        }
    }

    private async Task<ISqliteArchiveReader> ResolveReaderAsync(string attachmentId, CancellationToken ct)
    {
        if (files is not null)
        {
            var meta = await files.TryReadMetadataAsync(Id.Brain, attachmentId, ct).ConfigureAwait(true);
            if (meta is not null
                && AttachmentValidator.IsSqliteMediaType(meta.MediaType)
                && await files.TryResolveBlobPathAsync(Id.Brain, attachmentId, ct).ConfigureAwait(true) is { } blobPath)
            {
                return new DirectSqliteArchiveReader(blobPath);
            }
        }

        using var moduleScope = EnterModuleScope();
        return new NeuronAttachmentsArchiveReader(Brain.Get<IAttachments>(), attachmentId);
    }

    // NeuronBinder enforces DefaultMaximumArgumentBytes = 1,048,576 (1 MiB) on every neuron invocation
    // (both IPersonalMemory.SaveBatch and IMemoryEntry.Record), and System.Text.Json escapes non-ASCII
    // Cyrillic characters as 6-byte \u04xx sequences. Measure exact wire UTF-8 bytes and sub-batch cleanly.
    internal const int MaxSingleEntryWireBytes = 720 * 1024;
    internal const int MaxSaveBatchWireBytes = 800 * 1024;

    internal static async Task SavePageWithinArgumentBudgetAsync(
        IPersonalMemory memory,
        MemoryArchivePage page,
        CancellationToken ct)
    {
        var boundedItems = new (MemoryBatchItem Item, int WireBytes)[page.Items.Length];
        for (var i = 0; i < page.Items.Length; i++)
        {
            boundedItems[i] = BoundSingleItemWireBytes(page.Items[i]);
        }

        var entities = page.Entities ?? [];
        var links = page.Links ?? [];
        var graphWireBytes = MeasureWireBytes(entities, typeof(MemoryEntity[]))
                           + MeasureWireBytes(links, typeof(MemoryLink[]));

        var batches = new List<List<MemoryBatchItem>>();
        var currentBatch = new List<MemoryBatchItem>();
        var currentBytes = 64; // JSON array framing overhead

        foreach (var (item, itemBytes) in boundedItems)
        {
            if (currentBatch.Count > 0 && currentBytes + itemBytes > MaxSaveBatchWireBytes)
            {
                batches.Add(currentBatch);
                currentBatch = [];
                currentBytes = 64;
            }

            currentBatch.Add(item);
            currentBytes += itemBytes + 2;
        }

        if (currentBatch.Count > 0)
        {
            batches.Add(currentBatch);
        }

        for (var b = 0; b < batches.Count; b++)
        {
            var isLast = b == batches.Count - 1;
            var batchArray = batches[b].ToArray();
            if (!isLast)
            {
                await memory.SaveBatch(batchArray, graphEntities: null, graphLinks: null, ct).ConfigureAwait(true);
                continue;
            }

            var lastItemsBytes = MeasureWireBytes(batchArray, typeof(MemoryBatchItem[]));
            if (lastItemsBytes + graphWireBytes <= MaxSaveBatchWireBytes)
            {
                await memory.SaveBatch(batchArray, entities, links, ct).ConfigureAwait(true);
            }
            else
            {
                // Save items first without graph payload, then attach graph mutations to the lightweight last item
                // (re-saving a deterministic MemoryId is idempotent) in bounded graph chunks.
                if (batchArray.Length > 1)
                {
                    await memory.SaveBatch(batchArray[..^1], graphEntities: null, graphLinks: null, ct).ConfigureAwait(true);
                }

                var anchor = new[] { batchArray[^1] };
                const int GraphChunkSize = 250;
                var maxGraphSlices = Math.Max(
                    1,
                    Math.Max(
                        (entities.Length + GraphChunkSize - 1) / GraphChunkSize,
                        (links.Length + GraphChunkSize - 1) / GraphChunkSize));

                for (var s = 0; s < maxGraphSlices; s++)
                {
                    var entSlice = entities.Skip(s * GraphChunkSize).Take(GraphChunkSize).ToArray();
                    var linkSlice = links.Skip(s * GraphChunkSize).Take(GraphChunkSize).ToArray();
                    await memory.SaveBatch(anchor, entSlice, linkSlice, ct).ConfigureAwait(true);
                }
            }
        }
    }

    private static (MemoryBatchItem Item, int WireBytes) BoundSingleItemWireBytes(MemoryBatchItem item)
    {
        var bytes = MeasureWireBytes(item, typeof(MemoryBatchItem));
        if (bytes <= MaxSingleEntryWireBytes || item.Entry.Transcript is not { Length: > 1 } transcript)
        {
            return (item, bytes);
        }

        var keep = transcript.Length;
        var candidate = item;
        while (bytes > MaxSingleEntryWireBytes && keep > 1)
        {
            var ratio = (double)MaxSingleEntryWireBytes / bytes;
            var nextKeep = Math.Clamp((int)(keep * ratio * 0.9), 1, keep - 1);
            keep = nextKeep;
            candidate = item with
            {
                Entry = item.Entry with { Transcript = transcript[..keep] },
            };
            bytes = MeasureWireBytes(candidate, typeof(MemoryBatchItem));
        }

        return (candidate, bytes);
    }

    private static int MeasureWireBytes(object value, Type type)
        => DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(value, type).Length;
}
