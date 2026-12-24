using DigitalBrain;
using IntoChat.Chat;
using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.AI.Memory;

const string Script = "ino/ino-memory-import";
await foreach (var ev in Brain.On<AttachmentStored>(ct: ct))
{
    var a = ev.Signal;
    if (a.MediaType != "application/vnd.sqlite3") { continue; }
    var importers = Brain.Get<ISqliteImporters>();
    var match = await importers.Recognize(a.AttachmentId, ct: ct);
    if (!match.Matched)
    {
        await Brain.SendAsync(new PostChatAssistantReply(a.ConversationKey, "ino", match.Explain(a.FileName)), ct);
        continue;
    }
    await importers.Import(a.AttachmentId, a.FileName, match.ImporterId!, a.ConversationKey, Script, ct);
}
