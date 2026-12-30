using DigitalBrain;
using IntoChat.Sdk.AI.Agents;
using IntoChat.AI.Attachments;
using IntoChat.Sdk.Memory;

const string Script = "ino/ino-memory-import";
await foreach (var ev in Brain.On<AttachmentStored>(ct: ct))
{
    var a = ev.Signal;
    var isSqlite = string.Equals(a.MediaType, "application/vnd.sqlite3", StringComparison.OrdinalIgnoreCase);
    var isCalendar = string.Equals(a.MediaType, "text/calendar", StringComparison.OrdinalIgnoreCase);
    if (!isSqlite && !isCalendar) { continue; }
    var importers = Brain.Get<ISqliteImporters>();
    if (isCalendar)
    {
        await importers.Import(a.AttachmentId, a.FileName, "calendar-ics", a.ConversationKey, Script, ct);
        continue;
    }
    var match = await importers.Recognize(a.AttachmentId, ct: ct);
    if (!match.Matched)
    {
        await Brain.SendAsync(new PostChatAssistantReply(a.ConversationKey, "ino", match.Explain(a.FileName)), ct);
        continue;
    }
    await importers.Import(a.AttachmentId, a.FileName, match.ImporterId!, a.ConversationKey, Script, ct);
}
