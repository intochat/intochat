using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Memory;

const string Script = "ino/ino-recordings-import";
await foreach (var ev in Brain.On<AttachmentStored>(ct: ct))
{
    var a = ev.Signal;
    if (a.MediaType != "application/vnd.sqlite3") { continue; }
    var importers = Brain.Get<ISqliteImporters>();
    var match = await importers.Recognize(a.AttachmentId, ISqliteImporters.PlaudId, ct);
    if (!match.Matched) { continue; }
    await importers.Import(a.AttachmentId, a.FileName, match.ImporterId!, a.ConversationKey, Script, ct);
}
