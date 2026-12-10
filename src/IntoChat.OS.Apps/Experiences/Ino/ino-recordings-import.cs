using System.Globalization;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.RelateDb;

const int Page = 12; const long Window = 10 * 60 * 1000; const string Script = "ino/ino-recordings-import";
await foreach (var ev in Brain.On<AttachmentStored>(ct: ct))
{
    var a = ev.Signal;
    if (a.MediaType != "application/vnd.sqlite3") { continue; }
    var sql = Brain.Get<IAttachments>();
    var tables = await sql.Tables(a.AttachmentId, ct);
    if (!tables.Contains("recordings", StringComparer.Ordinal)) { continue; }
    var (hasSegments, hasContents) = (tables.Contains("transcript_segments", StringComparer.Ordinal), tables.Contains("content_objects", StringComparer.Ordinal));
    var recCols = (await sql.Query(a.AttachmentId, "SELECT name FROM pragma_table_info('recordings')", [], 64, ct))
        .Select(static c => c[0] ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
    var outlineCol = recCols.Contains("outline_json") ? "outline_json" : "NULL";
    var chat = Brain.Get<IConversation>(a.ConversationKey);
    var work = Brain.Get<IWork>(); var writer = Brain.Get<IMemoryWriter>(); var graph = Brain.Get<IRelateGraph>();
    WorkSnapshot? job = null;
    try
    {
        var total = (int)MemoryArchiveProjections.ParseLong((await sql.Query(a.AttachmentId, "SELECT COUNT(*) FROM recordings", [], 1, ct))[0][0]);
        job = await work.Begin(Script, a.AttachmentId, a.FileName, total, a.ConversationKey, ct);
        var (after, done) = job.Phase == "running" ? (job.Cursor, job.Done) : (0L, 0);
        await chat.PostReply("ino", done > 0 ? $"Resuming **{a.FileName}**: {done}/{total} recordings." : $"Importing **{a.FileName}** into memory: {total} recordings. I'll tell you when it's done.", ct: ct);
        while (true)
        {
            var rows = await sql.Query(a.AttachmentId,
                $"SELECT rowid, file_id, COALESCE(name, ''), start_at_ms, primary_summary_md, COALESCE(NULLIF(polished_transcript_text, ''), transcript_text), {outlineCol} FROM recordings WHERE rowid > @p0 ORDER BY rowid LIMIT @p1",
                [Num(after), Num(Page)], Page, ct);
            if (rows.Length == 0) { break; }
            var fileIds = rows.Select(static r => r[1]).Where(static id => !string.IsNullOrWhiteSpace(id)).ToArray();
            var ph = string.Join(",", Enumerable.Range(0, fileIds.Length).Select(static i => $"@p{i}"));
            var segRows = hasSegments && fileIds.Length > 0
                ? await sql.Query(a.AttachmentId, $"SELECT file_id, content_type, segment_index, speaker, text FROM transcript_segments WHERE file_id IN ({ph}) ORDER BY file_id, segment_index", fileIds!, IAttachments.MaxRows, ct)
                : null;
            var contentRows = hasContents && fileIds.Length > 0
                ? await sql.Query(a.AttachmentId, $"SELECT file_id, content_type, note_tab_name, text_content, items_json FROM content_objects WHERE file_id IN ({ph}) AND (text_content IS NOT NULL OR items_json IS NOT NULL)", fileIds!, 512, ct)
                : null;
            var starts = rows.Select(static r => MemoryArchiveProjections.ParseLong(r[3])).DefaultIfEmpty().ToArray();
            var meetings = await graph.QueryRead(
                "MATCH (m:Meeting) WHERE m.startAtMs >= $lo AND m.startAtMs <= $hi RETURN m.eventId AS id, m.title AS title, m.startAtMs AS at",
                new Dictionary<string, object?> { ["lo"] = starts.Min() - Window, ["hi"] = starts.Max() + Window }, 500, ct);
            var matches = (meetings.Succeeded ? meetings.Rows : [])
                .Select(static m => (AtMs: MemoryArchiveProjections.ParseLong(m["at"]?.ToString()), EventId: m["id"]?.ToString(), Title: m["title"]?.ToString())).ToArray();
            var (summaries, chunks, entities, links) = MemoryArchiveProjections.ProjectPlaudBatch(rows, matches, segRows, contentRows, Window);
            if (summaries.Length > 0) { await writer.Write(MemoryCollection.Summaries, summaries, ct); }
            for (var o = 0; o < chunks.Length; o += 256) { await writer.Write(MemoryCollection.Chunks, chunks[o..Math.Min(chunks.Length, o + 256)], ct); }
            for (var i = 0; i < entities.Length; i += 256) { await writer.Link(entities[i..Math.Min(entities.Length, i + 256)], [], ct); }
            for (var i = 0; i < links.Length; i += 256) { await writer.Link([], links[i..Math.Min(links.Length, i + 256)], ct); }
            after = MemoryArchiveProjections.ParseLong(rows[^1][0]); done += rows.Length;
            await work.Advance(job.WorkId, done, after, ct);
            if (rows.Length < Page) { break; }
        }
        await work.Complete(job.WorkId, ct);
        await chat.PostReply("ino", $"Finished importing **{a.FileName}**: {done} recordings are now in your memory.", ct: ct);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        System.Diagnostics.Trace.TraceError($"ino-recordings-import failed for {a.FileName}: {ex}");
        if (job is not null) { await work.Fail(job.WorkId, ex.Message, ct); }
        await chat.PostReply("ino", $"Import of **{a.FileName}** stopped: {ex.Message}", ct: ct);
    }
}
static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
