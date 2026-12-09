using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.RelateDb;

// Imports the `recordings` table of a Plaud export (see ino-memory-import.cs): summary + transcript chunks per recording,
// linked to the calendar meeting that started within ±10 minutes (already imported from this or another export).
const int Page = 10;
const int ChunkChars = 1800;
const long Window = 10 * 60 * 1000;

await foreach (var ev in Brain.On<ArchiveImportStep>(ct: ct))
{
    var s = ev.Signal;
    if (s.Table != "recordings") { continue; }
    var chat = Brain.Get<IConversation>(s.ConversationKey);
    try
    {
        var rows = await Brain.Get<IAttachments>().QuerySqlite(s.AttachmentId,
            "SELECT rowid, file_id, COALESCE(name, ''), start_at_ms, primary_summary_md, COALESCE(NULLIF(polished_transcript_text, ''), transcript_text) FROM recordings WHERE rowid > @p0 ORDER BY rowid LIMIT @p1",
            [s.AfterRowId.ToString(CultureInfo.InvariantCulture), Page.ToString(CultureInfo.InvariantCulture)], IAttachments.MaxRows);
        var starts = rows.Select(static r => L(r[3])).DefaultIfEmpty().ToArray();
        var meetings = await Brain.Get<IRelateGraph>().QueryRead(
            "MATCH (m:Meeting) WHERE m.startAtMs >= $lo AND m.startAtMs <= $hi RETURN m.eventId AS id, m.title AS title, m.startAtMs AS at",
            new Dictionary<string, object?> { ["lo"] = starts.Min() - Window, ["hi"] = starts.Max() + Window }, 500, ct);
        var summaries = new List<MemoryDocument>();
        var chunks = new List<MemoryDocument>();
        foreach (var r in rows)
        {
            var (fileId, startMs) = (r[1]!, L(r[3]));
            var at = DateTimeOffset.FromUnixTimeMilliseconds(startMs);
            var meeting = (meetings.Succeeded ? meetings.Rows : []).Select(m => (m, d: Math.Abs(L(m["at"]?.ToString()) - startMs))).Where(x => x.d <= Window).OrderBy(x => x.d).Select(x => x.m).FirstOrDefault();
            var title = r[2] is { Length: > 0 } t ? t : meeting?["title"]?.ToString() ?? "(recording)";
            var header = $"[{at:yyyy-MM-dd HH:mm}Z | {meeting?["title"] ?? title}]";
            var meetingId = meeting?["id"]?.ToString();
            if (r[4] is { Length: > 0 } summary) { summaries.Add(new MemoryDocument(Hash("summary", fileId), "recording_summary", title, $"{header}\n{summary}", at, fileId, meetingId)); }
            var transcript = r[5] ?? "";
            for (var i = 0; i * ChunkChars < transcript.Length; i++)
            {
                var part = transcript.Substring(i * ChunkChars, Math.Min(ChunkChars, transcript.Length - (i * ChunkChars)));
                chunks.Add(new MemoryDocument(Hash("transcript", fileId, i.ToString(CultureInfo.InvariantCulture)), "transcript_chunk", title, $"{header}\n{part}", at, fileId, meetingId));
            }
        }

        var memory = Brain.Get<IPersonalMemory>();
        foreach (var batch in summaries.Chunk(128)) { await memory.Index(MemoryCollection.Summaries, batch, ct); }
        foreach (var batch in chunks.Chunk(128)) { await memory.Index(MemoryCollection.Chunks, batch, ct); }

        var done = s.Done + rows.Length;
        if (rows.Length == Page) { await Brain.Publish(s with { AfterRowId = L(rows[^1][0]), Done = done }, ct); continue; }
        await Brain.Publish(new ArchiveImportFinished(s.AttachmentId, s.FileName, done, null), ct);
        await chat.PostReply("ino", $"Finished importing **{s.FileName}**: {done} items are now in your memory.", ct: ct);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        System.Diagnostics.Trace.TraceWarning($"Archive import of {s.FileName} failed: {ex}");
        await Brain.Publish(new ArchiveImportFinished(s.AttachmentId, s.FileName, s.Done, ex.Message), ct);
        await chat.PostReply("ino", $"Import of **{s.FileName}** stopped after {s.Done} items: {ex.Message}", ct: ct);
    }
}

static string Hash(params string[] parts) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)))[..16]);
static long L(string? v) => long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
