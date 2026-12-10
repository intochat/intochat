using System.Globalization;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.RelateDb;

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

internal interface ISqliteImporter
{
    string Id { get; }
    string Noun { get; }
    string DefaultOwnerScript { get; }
    bool CanImport(TableSchema schema);
    Task<int> CountAsync(IAttachments sql, TableSchema schema, string attachmentId, CancellationToken ct);
    Task<int> ImportAsync(
        IAttachments sql,
        TableSchema schema,
        IMemoryWriter writer,
        IRelateGraph graph,
        IWork work,
        WorkSnapshot job,
        IConversation chat,
        string attachmentId,
        string fileName,
        CancellationToken ct);
}

internal sealed class CalendarSqliteImporter : ISqliteImporter
{
    private const int Page = 200;

    public string Id => ISqliteImporters.CalendarId;
    public string Noun => "meetings";
    public string DefaultOwnerScript => "ino/ino-memory-import";

    public bool CanImport(TableSchema schema)
    {
        if (!schema.HasTable("events")) { return false; }
        var cols = schema.ColumnsOf("events");
        return (cols.Contains("event_ref") || cols.Contains("event_id") || cols.Contains("id"))
            && (cols.Contains("start_ms") || cols.Contains("start_time_ms") || cols.Contains("start_at_ms"));
    }

    public async Task<int> CountAsync(IAttachments sql, TableSchema schema, string attachmentId, CancellationToken ct)
    {
        var statusFilter = StatusFilter(schema);
        var res = await sql.Query(attachmentId, $"SELECT COUNT(*) FROM events WHERE 1=1 {statusFilter}", [], 1, ct).ConfigureAwait(true);
        return (int)MemoryArchiveProjections.ParseLong(res.FirstOrDefault()?.FirstOrDefault());
    }

    public async Task<int> ImportAsync(
        IAttachments sql,
        TableSchema schema,
        IMemoryWriter writer,
        IRelateGraph graph,
        IWork work,
        WorkSnapshot job,
        IConversation chat,
        string attachmentId,
        string fileName,
        CancellationToken ct)
    {
        var (after, done) = job.Phase == "running" ? (job.Cursor, job.Done) : (0L, 0);
        if (done == 0)
        {
            try { await graph.Mutate("MATCH (m:Meeting) WHERE m.seriesKey IS NOT NULL AND NOT (m)--() DETACH DELETE m", ct: ct).ConfigureAwait(true); }
            catch (Exception ex) when (ex is not OperationCanceledException) { System.Diagnostics.Trace.TraceWarning($"CalendarSqliteImporter cleanup skipped: {ex.Message}"); }
        }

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

        string?[][]? attendeeRows = null;
        if (schema.HasTable("event_attendees"))
        {
            var attStatusFilter = schema.ColumnsOf("event_attendees").Contains("response_status")
                ? "WHERE COALESCE(response_status, 'accepted') != 'declined'"
                : "";
            var attRef = schema.SelectOrNull("event_attendees", "event_ref", "event_id");
            var attEmail = schema.SelectOrNull("event_attendees", "email");
            var attName = schema.SelectOrNull("event_attendees", "display_name", "name");
            var attOrg = schema.SelectOrNull("event_attendees", "organizer");
            attendeeRows = await sql.Query(
                attachmentId,
                $"SELECT {attRef}, {attEmail}, {attName}, {attOrg} FROM event_attendees {attStatusFilter}",
                [],
                IAttachments.MaxRows,
                ct).ConfigureAwait(true);
        }

        var pages = 0;
        while (true)
        {
            var rows = await sql.Query(
                attachmentId,
                $"SELECT rowid, {idExpr}, {titleExpr}, {descExpr}, {startExpr}, {endExpr}, {attendeesExpr}, {optionalCols} FROM events WHERE rowid > @p0 {statusFilter} ORDER BY rowid LIMIT @p1",
                [Num(after), Num(Page)],
                Page,
                ct).ConfigureAwait(true);
            if (rows.Length == 0) { break; }

            var (notes, entities, links) = MemoryArchiveProjections.ProjectCalendarBatch(rows, attendeeRows);
            if (notes.Length > 0) { await writer.Write(MemoryCollection.Summaries, notes, ct).ConfigureAwait(true); }
            for (var i = 0; i < entities.Length; i += 256)
            {
                await writer.Link(entities[i..Math.Min(entities.Length, i + 256)], [], ct).ConfigureAwait(true);
            }
            for (var i = 0; i < links.Length; i += 256)
            {
                await writer.Link([], links[i..Math.Min(links.Length, i + 256)], ct).ConfigureAwait(true);
            }

            after = MemoryArchiveProjections.ParseLong(rows[^1][0]);
            done += rows.Length;
            pages++;
            await work.Advance(job.WorkId, done, after, ct).ConfigureAwait(true);
            if (rows.Length == Page && pages % 3 == 0 && job.Total > Page)
            {
                await chat.PostReply("ino", $"Progress importing **{fileName}**: {done}/{job.Total} meetings.", ct: ct).ConfigureAwait(true);
            }
            if (rows.Length < Page) { break; }
        }

        return done;
    }

    private static string StatusFilter(TableSchema schema)
        => schema.ColumnsOf("events").Contains("status") ? "AND COALESCE(status, 'confirmed') != 'cancelled'" : "";

    private static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
}

internal sealed class PlaudSqliteImporter : ISqliteImporter
{
    private const int Page = 12;
    private const long Window = 10 * 60 * 1000;

    public string Id => ISqliteImporters.PlaudId;
    public string Noun => "recordings";
    public string DefaultOwnerScript => "ino/ino-recordings-import";

    public bool CanImport(TableSchema schema)
    {
        if (!schema.HasTable("recordings")) { return false; }
        var cols = schema.ColumnsOf("recordings");
        return (cols.Contains("file_id") || cols.Contains("id"))
            && (cols.Contains("transcript_text") || cols.Contains("polished_transcript_text") || cols.Contains("primary_summary_md") || cols.Contains("summary"));
    }

    public async Task<int> CountAsync(IAttachments sql, TableSchema schema, string attachmentId, CancellationToken ct)
    {
        var res = await sql.Query(attachmentId, "SELECT COUNT(*) FROM recordings", [], 1, ct).ConfigureAwait(true);
        return (int)MemoryArchiveProjections.ParseLong(res.FirstOrDefault()?.FirstOrDefault());
    }

    public async Task<int> ImportAsync(
        IAttachments sql,
        TableSchema schema,
        IMemoryWriter writer,
        IRelateGraph graph,
        IWork work,
        WorkSnapshot job,
        IConversation chat,
        string attachmentId,
        string fileName,
        CancellationToken ct)
    {
        var (after, done) = job.Phase == "running" ? (job.Cursor, job.Done) : (0L, 0);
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

        var pages = 0;
        while (true)
        {
            var rows = await sql.Query(
                attachmentId,
                $"SELECT rowid, {fileIdExpr}, {nameExpr}, {startExpr}, {summaryExpr}, {transcriptExpr}, {outlineExpr} FROM recordings WHERE rowid > @p0 ORDER BY rowid LIMIT @p1",
                [Num(after), Num(Page)],
                Page,
                ct).ConfigureAwait(true);
            if (rows.Length == 0) { break; }

            var fileIds = rows.Select(static r => r[1]).Where(static id => !string.IsNullOrWhiteSpace(id)).ToArray();
            var ph = string.Join(",", Enumerable.Range(0, fileIds.Length).Select(static i => $"@p{i}"));
            var segRows = hasSegments && fileIds.Length > 0
                ? await sql.Query(attachmentId, $"SELECT file_id, content_type, segment_index, speaker, text FROM transcript_segments WHERE file_id IN ({ph}) ORDER BY file_id, segment_index", fileIds!, IAttachments.MaxRows, ct).ConfigureAwait(true)
                : null;
            var contentRows = hasContents && fileIds.Length > 0
                ? await sql.Query(attachmentId, $"SELECT file_id, content_type, note_tab_name, text_content, items_json FROM content_objects WHERE file_id IN ({ph}) AND (text_content IS NOT NULL OR items_json IS NOT NULL)", fileIds!, 512, ct).ConfigureAwait(true)
                : null;

            var starts = rows.Select(static r => MemoryArchiveProjections.ParseLong(r[3])).DefaultIfEmpty().ToArray();
            var meetings = await graph.QueryRead(
                "MATCH (m:Meeting) WHERE m.startAtMs >= $lo AND m.startAtMs <= $hi RETURN m.eventId AS id, m.title AS title, m.startAtMs AS at",
                new Dictionary<string, object?> { ["lo"] = starts.Min() - Window, ["hi"] = starts.Max() + Window },
                500,
                ct).ConfigureAwait(true);
            var matches = (meetings.Succeeded ? meetings.Rows : [])
                .Select(static m => (AtMs: MemoryArchiveProjections.ParseLong(m["at"]?.ToString()), EventId: m["id"]?.ToString(), Title: m["title"]?.ToString()))
                .ToArray();

            var (summaries, chunks, entities, links) = MemoryArchiveProjections.ProjectPlaudBatch(rows, matches, segRows, contentRows, Window);
            if (summaries.Length > 0) { await writer.Write(MemoryCollection.Summaries, summaries, ct).ConfigureAwait(true); }
            for (var o = 0; o < chunks.Length; o += 256)
            {
                await writer.Write(MemoryCollection.Chunks, chunks[o..Math.Min(chunks.Length, o + 256)], ct).ConfigureAwait(true);
            }
            for (var i = 0; i < entities.Length; i += 256)
            {
                await writer.Link(entities[i..Math.Min(entities.Length, i + 256)], [], ct).ConfigureAwait(true);
            }
            for (var i = 0; i < links.Length; i += 256)
            {
                await writer.Link([], links[i..Math.Min(links.Length, i + 256)], ct).ConfigureAwait(true);
            }

            after = MemoryArchiveProjections.ParseLong(rows[^1][0]);
            done += rows.Length;
            pages++;
            await work.Advance(job.WorkId, done, after, ct).ConfigureAwait(true);
            if (rows.Length == Page && pages % 3 == 0 && job.Total > Page)
            {
                await chat.PostReply("ino", $"Progress importing **{fileName}**: {done}/{job.Total} recordings.", ct: ct).ConfigureAwait(true);
            }
            if (rows.Length < Page) { break; }
        }

        return done;
    }

    private static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
}

[Neuron("ai.sqlite-importers")]
internal sealed class SqliteImportersNeuron : Neuron, ISqliteImporters
{
    static SqliteImportersNeuron()
    {
        DigitalBrain.Invocation.RuntimeProtocol.Register(WorkJsonContext.Default);
    }

    private static readonly ISqliteImporter[] Importers =
    [
        new CalendarSqliteImporter(),
        new PlaudSqliteImporter(),
    ];

    public async Task<ImportRecognition> Recognize(string attachmentId, string? expectedImporterId = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);

        var sql = Get<IAttachments>();
        var schema = await InspectSchemaAsync(sql, attachmentId, ct).ConfigureAwait(true);
        var tables = schema.Columns.Keys.OrderBy(static k => k, StringComparer.Ordinal).ToArray();

        foreach (var importer in Importers)
        {
            if (!string.IsNullOrWhiteSpace(expectedImporterId) && !string.Equals(importer.Id, expectedImporterId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (importer.CanImport(schema))
            {
                var total = await importer.CountAsync(sql, schema, attachmentId, ct).ConfigureAwait(true);
                return new ImportRecognition(true, importer.Id, total, tables, importer.Noun);
            }
        }

        return new ImportRecognition(false, null, 0, tables);
    }

    public async Task<int> Import(
        string attachmentId,
        string fileName,
        string importerId,
        string conversationKey,
        string? ownerScriptId = null,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(importerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);

        var importer = Importers.FirstOrDefault(i => string.Equals(i.Id, importerId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown SQLite importer '{importerId}'.", nameof(importerId));

        var sql = Get<IAttachments>();
        var schema = await InspectSchemaAsync(sql, attachmentId, ct).ConfigureAwait(true);
        if (!importer.CanImport(schema))
        {
            throw new InvalidOperationException($"Attachment '{fileName}' does not match '{importer.Id}' SQLite schema.");
        }

        var chat = Get<IConversation>(conversationKey);
        var work = Get<IWork>();
        var writer = Get<IMemoryWriter>();
        var graph = Get<IRelateGraph>();
        var scriptOwner = string.IsNullOrWhiteSpace(ownerScriptId) ? importer.DefaultOwnerScript : ownerScriptId.Trim();

        WorkSnapshot? job = null;
        try
        {
            var total = await importer.CountAsync(sql, schema, attachmentId, ct).ConfigureAwait(true);
            job = await work.Begin(scriptOwner, attachmentId, fileName, total, conversationKey, ct).ConfigureAwait(true);
            if (job.Done > 0)
            {
                await chat.PostReply("ino", $"Resuming **{fileName}**: {job.Done}/{total} {importer.Noun}.", ct: ct).ConfigureAwait(true);
            }

            var done = await importer.ImportAsync(sql, schema, writer, graph, work, job, chat, attachmentId, fileName, ct).ConfigureAwait(true);
            await work.Complete(job.WorkId, ct).ConfigureAwait(true);
            await chat.PostReply("ino", $"Finished importing **{fileName}**: {done} {importer.Noun} are now in your memory.", ct: ct).ConfigureAwait(true);
            return done;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceError($"SqliteImportersNeuron ({importer.Id}) failed for {fileName}: {ex}");
            if (job is not null)
            {
                await work.Fail(job.WorkId, ex.Message, ct).ConfigureAwait(true);
            }
            await chat.PostReply("ino", $"Import of **{fileName}** stopped: {ex.Message}", ct: ct).ConfigureAwait(true);
            throw;
        }
    }

    internal static async Task<TableSchema> InspectSchemaAsync(IAttachments sql, string attachmentId, CancellationToken ct)
    {
        var tables = await sql.Tables(attachmentId, ct).ConfigureAwait(true);
        var map = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in tables)
        {
            if (string.IsNullOrWhiteSpace(table) || !table.All(static ch => char.IsLetterOrDigit(ch) || ch == '_'))
            {
                continue;
            }
            var cols = await sql.Columns(attachmentId, table, ct).ConfigureAwait(true);
            map[table] = cols.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        return new TableSchema(map);
    }

    private T Get<T>() where T : class => Brain.Get<T>();

    private T Get<T>(string key) where T : class => Brain.Get<T>(key);
}
