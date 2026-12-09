using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.RelateDb;
const int Page = 10, ChunkChars = 1800; const long Window = 10 * 60 * 1000; const string Script = "ino/ino-recordings-import";
await foreach (var ev in Brain.On<AttachmentStored>(ct: ct))
{
    var a = ev.Signal;
    if (a.MediaType != "application/vnd.sqlite3") { continue; }
    var sql = Brain.Get<IAttachments>();
    if (!(await sql.Tables(a.AttachmentId, ct)).Contains("recordings", StringComparer.Ordinal)) { continue; }
    var chat = Brain.Get<IConversation>(a.ConversationKey);
    WorkSnapshot? job = null; var work = Brain.Get<IWork>();
    var writer = Brain.Get<IMemoryWriter>();
    var graph = Brain.Get<IRelateGraph>();
    try
    {
        var total = (int)L((await sql.Query(a.AttachmentId, "SELECT COUNT(*) FROM recordings", [], 1, ct))[0][0]);
        job = await work.Begin(Script, a.AttachmentId, a.FileName, total, a.ConversationKey, ct);
        var after = job.Phase == "running" ? job.Cursor : 0; var done = job.Phase == "running" ? job.Done : 0;
        await chat.PostReply("ino", done > 0 ? $"Resuming **{a.FileName}**: {done}/{total} recordings." : $"Importing **{a.FileName}** into memory: {total} recordings. I'll tell you when it's done.", ct: ct);
        while (true)
        {
            var rows = await sql.Query(a.AttachmentId,
                "SELECT rowid, file_id, COALESCE(name, ''), start_at_ms, primary_summary_md, COALESCE(NULLIF(polished_transcript_text, ''), transcript_text) FROM recordings WHERE rowid > @p0 ORDER BY rowid LIMIT @p1",
                [Num(after), Num(Page)], Page, ct);
            if (rows.Length == 0) { break; }
            var starts = rows.Select(static r => L(r[3])).DefaultIfEmpty().ToArray();
            var meetings = await graph.QueryRead(
                "MATCH (m:Meeting) WHERE m.startAtMs >= $lo AND m.startAtMs <= $hi RETURN m.eventId AS id, m.title AS title, m.startAtMs AS at",
                new Dictionary<string, object?> { ["lo"] = starts.Min() - Window, ["hi"] = starts.Max() + Window }, 500, ct);
            var matches = (meetings.Succeeded ? meetings.Rows : [])
                .Select(static m => (At: L(m["at"]?.ToString()), Id: m["id"]?.ToString(), Title: m["title"]?.ToString()))
                .ToArray();
            var summaries = new List<MemoryWriteNote>(); var chunks = new List<MemoryWriteNote>(); var recordings = new List<MemoryEntity>(); var links = new List<MemoryLink>();
            foreach (var r in rows)
            {
                var (fileId, startMs) = (r[1]!, L(r[3]));
                var at = DateTimeOffset.FromUnixTimeMilliseconds(startMs);
                var meeting = matches.Where(m => Math.Abs(m.At - startMs) <= Window).OrderBy(m => Math.Abs(m.At - startMs)).FirstOrDefault();
                var title = r[2] is { Length: > 0 } t ? t : meeting.Title ?? "(recording)";
                var header = $"[{at:yyyy-MM-dd HH:mm}Z | {meeting.Title ?? title}]";
                var meetingId = meeting.Id;
                var facets = new Dictionary<string, string?> { [MemoryFacets.RecordingFileId] = fileId, [MemoryFacets.MeetingEventRef] = meetingId };
                if (r[4] is { Length: > 0 } summary) { summaries.Add(new(Hash("summary", fileId), "recording_summary", title, $"{header}\n{summary}", at, facets)); }
                var transcript = r[5] ?? "";
                for (var i = 0; i * ChunkChars < transcript.Length; i++)
                {
                    var part = transcript.Substring(i * ChunkChars, Math.Min(ChunkChars, transcript.Length - (i * ChunkChars)));
                    chunks.Add(new(Hash("transcript", fileId, i.ToString(CultureInfo.InvariantCulture)), "transcript_chunk", title, $"{header}\n{part}", at, facets));
                }
                recordings.Add(new("Recording", "fileId", fileId, new Dictionary<string, object?> { ["title"] = title, ["startAtMs"] = startMs }));
                if (!string.IsNullOrWhiteSpace(meetingId)) { links.Add(new("Recording", "fileId", fileId, "RECORDING_OF", "Meeting", "eventId", meetingId)); }
            }
            if (summaries.Count > 0) { await writer.Write(MemoryCollection.Summaries, [.. summaries], ct); }
            if (chunks.Count > 0) { await writer.Write(MemoryCollection.Chunks, [.. chunks], ct); }
            if (recordings.Count > 0) { await writer.Link([.. recordings], [.. links], ct); }
            after = L(rows[^1][0]); done += rows.Length; await work.Advance(job.WorkId, done, after, ct);
            if (rows.Length < Page) { break; }
        }
        await work.Complete(job.WorkId, ct); await chat.PostReply("ino", $"Finished importing **{a.FileName}**: {done} recordings are now in your memory.", ct: ct);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        System.Diagnostics.Trace.TraceError($"ino-recordings-import failed for {a.FileName}: {ex}");
        if (job is not null) { await work.Fail(job.WorkId, ex.Message, ct); }
        await chat.PostReply("ino", $"Import of **{a.FileName}** stopped: {ex.Message}", ct: ct);
    }
}
static string Hash(params string[] parts) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)))[..16]);
static long L(string? v) => long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
