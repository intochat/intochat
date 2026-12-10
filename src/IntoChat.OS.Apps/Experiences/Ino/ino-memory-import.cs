using System.Globalization;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.RelateDb;

const int Page = 200;
const string Script = "ino/ino-memory-import";
await foreach (var ev in Brain.On<AttachmentStored>(ct: ct))
{
    var a = ev.Signal;
    if (a.MediaType != "application/vnd.sqlite3") { continue; }
    var sql = Brain.Get<IAttachments>();
    var tables = await sql.Tables(a.AttachmentId, ct);
    if (!tables.Contains("events", StringComparer.Ordinal)) { continue; }
    var hasAttendeesTable = tables.Contains("event_attendees", StringComparer.Ordinal);
    var cols = (await sql.Query(a.AttachmentId, "SELECT name FROM pragma_table_info('events')", [], 64, ct))
        .Select(static c => c[0] ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
    string Col(string name) => cols.Contains(name) ? name : "NULL";
    var selectCols = $"{Col("organizer_email")}, {Col("recurring_event_id")}, {Col("recurring")}, {Col("calendar_id")}, {Col("calendar_name")}";
    var statusFilter = cols.Contains("status") ? "AND COALESCE(status, 'confirmed') != 'cancelled'" : "";

    var chat = Brain.Get<IConversation>(a.ConversationKey);
    var work = Brain.Get<IWork>();
    var writer = Brain.Get<IMemoryWriter>();
    WorkSnapshot? job = null;
    try
    {
        var total = (int)MemoryArchiveProjections.ParseLong((await sql.Query(a.AttachmentId, $"SELECT COUNT(*) FROM events WHERE 1=1 {statusFilter}", [], 1, ct))[0][0]);
        job = await work.Begin(Script, a.AttachmentId, a.FileName, total, a.ConversationKey, ct);
        var (after, done) = job.Phase == "running" ? (job.Cursor, job.Done) : (0L, 0);
        if (done == 0)
        {
            try { await Brain.Get<IRelateGraph>().Mutate("MATCH (m:Meeting) WHERE m.seriesKey IS NOT NULL AND NOT (m)--() DETACH DELETE m", ct: ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { System.Diagnostics.Trace.TraceWarning($"ino-memory-import legacy cleanup skipped: {ex.Message}"); }
        }
        await chat.PostReply("ino", done > 0 ? $"Resuming **{a.FileName}**: {done}/{total} meetings." : $"Importing **{a.FileName}** into memory: {total} meetings. I'll tell you when it's done.", ct: ct);

        string?[][]? attendeeRows = hasAttendeesTable
            ? await sql.Query(a.AttachmentId, "SELECT event_ref, email, display_name, organizer FROM event_attendees WHERE COALESCE(response_status, 'accepted') != 'declined'", [], IAttachments.MaxRows, ct)
            : null;

        while (true)
        {
            var rows = await sql.Query(a.AttachmentId,
                $"SELECT rowid, COALESCE(event_ref, event_id), COALESCE(title, ''), description, start_ms, end_ms, attendees_emails, {selectCols} FROM events WHERE rowid > @p0 {statusFilter} ORDER BY rowid LIMIT @p1",
                [Num(after), Num(Page)], Page, ct);
            if (rows.Length == 0) { break; }

            var (notes, entities, links) = MemoryArchiveProjections.ProjectCalendarBatch(rows, attendeeRows);
            if (notes.Length > 0) { await writer.Write(MemoryCollection.Summaries, notes, ct); }
            for (var i = 0; i < entities.Length; i += 256) { await writer.Link(entities[i..Math.Min(entities.Length, i + 256)], [], ct); }
            for (var i = 0; i < links.Length; i += 256) { await writer.Link([], links[i..Math.Min(links.Length, i + 256)], ct); }

            after = MemoryArchiveProjections.ParseLong(rows[^1][0]);
            done += rows.Length;
            await work.Advance(job.WorkId, done, after, ct);
            if (rows.Length < Page) { break; }
        }

        await work.Complete(job.WorkId, ct);
        await chat.PostReply("ino", $"Finished importing **{a.FileName}**: {done} meetings are now in your memory.", ct: ct);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        System.Diagnostics.Trace.TraceError($"ino-memory-import failed for {a.FileName}: {ex}");
        if (job is not null) { await work.Fail(job.WorkId, ex.Message, ct); }
        await chat.PostReply("ino", $"Import of **{a.FileName}** stopped: {ex.Message}", ct: ct);
    }
}

static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
