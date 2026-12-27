using DigitalBrain;
using IntoChat.Sdk.AI.Agents;
using static IntoChat.Sdk.UI.Theme.Ui;

await foreach (var ev in Brain.On<UserMessagePosted>(ct: ct))
{
    var posted = ev.Signal;
    await Brain.Publish(
        new DirectAssistantReplyRequested(posted.Id, posted.EntryId, posted.Text, "You are a helpful assistant."),
        ct);
}
