using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;

const int Page = 200;
const string Script = "ino/ino-memory-import";

await foreach (var ev in Brain.On<AttachmentStored>(ct: ct))
{
    var a = ev.Signal;
    if (a.MediaType != "application/vnd.sqlite3") { continue; }
    var sql = Brain.Get<IAttachments>();
    if (!(await sql.Tables(a.AttachmentId, ct)).Contains("events", StringComparer.Ordinal)) { continue; }

    var chat = Brain.Get<IConversation>(a.ConversationKey);
    var cursor = Brain.Get<IWorkCursor>();
    var writer = Brain.Get<IMemoryWriter>();
    var after = await cursor.Get(Script, a.AttachmentId, ct);
    try
    {
        var total = (int)L((await sql.Query(a.AttachmentId, "SELECT COUNT(*) FROM events", [], 1, ct))[0][0]);
        await chat.PostReply("ino", $"Importing **{a.FileName}** into memory: {total} meetings. I'll tell you when it's done.", ct: ct);

        var done = 0;
        while (true)
        {
            var rows = await sql.Query(a.AttachmentId,
                "SELECT rowid, COALESCE(event_ref, event_id), COALESCE(title, ''), description, start_ms, end_ms, attendees_emails FROM events WHERE rowid > @p0 ORDER BY rowid LIMIT @p1",
                [Num(after), Num(Page)], Page, ct);
            if (rows.Length == 0) { break; }

            await writer.Write(MemoryCollection.Summaries, [.. rows.Select(Doc)], ct);
            await writer.Link([.. rows.Select(Entity)], [], ct);

            after = L(rows[^1][0]);
            done += rows.Length;
            await cursor.Set(Script, a.AttachmentId, after, ct);
            if (rows.Length < Page) { break; }
        }

        await chat.PostReply("ino", $"Finished importing **{a.FileName}**: {done} meetings are now in your memory.", ct: ct);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        await chat.PostReply("ino", $"Import of **{a.FileName}** stopped: {ex.Message}", ct: ct);
    }
}

static MemoryWriteNote Doc(string?[] r)
{
    var start = DateTimeOffset.FromUnixTimeMilliseconds(L(r[4]));
    var end = DateTimeOffset.FromUnixTimeMilliseconds(L(r[5]));
    var people = (r[6] ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var title = r[2] is { Length: > 0 } t ? t : "(untitled meeting)";
    var text = $"[{start:yyyy-MM-dd HH:mm}–{end:HH:mm}Z | {string.Join(", ", people)}]\n{title}\n{r[3]}";
    return new MemoryWriteNote(
        Hash("meeting", r[1]!), "calendar_meeting", title, text.Length > 2000 ? text[..2000] : text, start,
        new Dictionary<string, string?> { [MemoryFacets.MeetingEventRef] = r[1], [MemoryFacets.Participants] = string.Join(",", people) });
}

static MemoryEntity Entity(string?[] r)
{
    var people = (r[6] ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    return new MemoryEntity("Meeting", "eventId", r[1]!,
        new Dictionary<string, object?> { ["title"] = r[2], ["startAtMs"] = L(r[4]), ["attendees"] = people });
}

static string Hash(params string[] parts) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', parts)))[..16]);
static long L(string? v) => long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
static string Num(long v) => v.ToString(CultureInfo.InvariantCulture);
