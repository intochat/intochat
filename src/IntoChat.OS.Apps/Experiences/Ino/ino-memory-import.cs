using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;

// Imports a chat-attached Calendar/Plaud SQLite export, one page per ArchiveImportStep (replayed after a restart).
// Table "" plans the import; this script imports `events`, ino-recordings-import.cs imports `recordings`.
const int Page = 200;

await foreach (var ev in Brain.On<ArchiveImportStep>(ct: ct))
{
    var s = ev.Signal;
    if (s.Table is not ("" or "events")) { continue; }
    var chat = Brain.Get<IConversation>(s.ConversationKey);
    try
    {
        if (s.Table == "")
        {
            var tables = (await Q(s, "SELECT name FROM sqlite_master WHERE type = 'table'")).Select(static r => r[0]).ToHashSet();
            var meetings = tables.Contains("events") ? await Count(s, "events") : 0;
            var recordings = tables.Contains("recordings") ? await Count(s, "recordings") : 0;
            if (meetings + recordings == 0)
            {
                await chat.PostReply("ino", $"**{s.FileName}** has no Calendar `events` or Plaud `recordings` table, so nothing was imported.", ct: ct);
                continue;
            }

            await chat.PostReply("ino", $"Importing **{s.FileName}** into your memory: {meetings} meetings, {recordings} recordings. I'll tell you when it's done.", ct: ct);
            await Brain.Publish(s with { Table = meetings > 0 ? "events" : "recordings", Total = meetings + recordings }, ct);
            continue;
        }

        var rows = await Q(s, "SELECT rowid, COALESCE(event_ref, event_id), COALESCE(title, ''), description, start_ms, end_ms, attendees_emails FROM events WHERE rowid > @p0 ORDER BY rowid LIMIT @p1", Num(s.AfterRowId), Num(Page));
        var docs = new List<MemoryDocument>();
        foreach (var r in rows)
        {
            var (start, end) = (DateTimeOffset.FromUnixTimeMilliseconds(L(r[4])), DateTimeOffset.FromUnixTimeMilliseconds(L(r[5])));
            var people = (r[6] ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var title = r[2] is { Length: > 0 } t ? t : "(untitled meeting)";
            var text = $"[{start:yyyy-MM-dd HH:mm}–{end:HH:mm}Z | {string.Join(", ", people)}]\n{title}\n{r[3]}";
            docs.Add(new MemoryDocument(Hash("meeting", r[1]!), "calendar_meeting", title, text.Length > 2000 ? text[..2000] : text, start, MeetingEventRef: r[1], Participants: people));
        }

        foreach (var batch in docs.Chunk(128)) { await Brain.Get<IPersonalMemory>().Index(MemoryCollection.Summaries, batch, ct); }

        var done = s.Done + rows.Length;
        if (rows.Length == Page) { await Brain.Publish(s with { AfterRowId = L(rows[^1][0]), Done = done }, ct); }
        else if (done < s.Total) { await Brain.Publish(s with { Table = "recordings", AfterRowId = 0, Done = done }, ct); }
        else
        {
            await Brain.Publish(new ArchiveImportFinished(s.AttachmentId, s.FileName, done, null), ct);
            await chat.PostReply("ino", $"Finished importing **{s.FileName}**: {done} items are now in your memory.", ct: ct);
        }
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        System.Diagnostics.Trace.TraceWarning($"Archive import of {s.FileName} failed: {ex}");
        await Brain.Publish(new ArchiveImportFinished(s.AttachmentId, s.FileName, s.Done, ex.Message), ct);
        await chat.PostReply("ino", $"Import of **{s.FileName}** stopped after {s.Done} items: {ex.Message}", ct: ct);
    }
}

Task<string?[][]> Q(ArchiveImportStep s, string sql, params string?[] p) => Brain.Get<IAttachments>().QuerySqlite(s.AttachmentId, sql, p, IAttachments.MaxRows);
async Task<int> Count(ArchiveImportStep s, string table) => (int)L((await Q(s, $"SELECT COUNT(*) FROM {table}"))[0][0]);
static string Hash(params string[] parts) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)))[..16]);
static long L(string? v) => long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
