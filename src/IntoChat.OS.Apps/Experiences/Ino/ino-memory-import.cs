using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Flutter.Conversations;

const string Script = "ino/ino-memory-import";
await foreach (var ev in Brain.On<AttachmentStored>(ct: ct))
{
    var a = ev.Signal;
    if (a.MediaType != "application/vnd.sqlite3") { continue; }
    var importers = Brain.Get<ISqliteImporters>();
    var match = await importers.Recognize(a.AttachmentId, ct: ct);
    if (!match.Matched)
    {
        await Brain.Get<IConversation>(a.ConversationKey).PostReply("ino", match.Explain(a.FileName), ct: ct);
        continue;
    }
    if (match.ImporterId != ISqliteImporters.CalendarId) { continue; }
    await importers.Import(a.AttachmentId, a.FileName, match.ImporterId!, a.ConversationKey, Script, ct);
}
