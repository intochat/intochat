using DigitalBrain;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;

await foreach (var ev in Brain.On<DirectAssistantReplyRequested>(ct: ct))
{
    var requested = ev.Signal;
    var conversationKey = string.IsNullOrWhiteSpace(requested.ConversationKey)
        ? IConversation.KeyOf(requested.Id)
        : requested.ConversationKey;
    var conversation = Brain.Get<IConversation>(conversationKey);
    var llm = Brain.Get<ILLM>();

    var handle = await conversation.BeginReply("ino", requested.EntryId.Value, ct);
    var model = string.IsNullOrWhiteSpace(requested.ModelId)
        ? null
        : new ModelSelection(requested.ModelId);

    await foreach (var delta in llm.StreamAsync(requested.Text, requested.SystemContext, model, ct))
    {
        if (!string.IsNullOrEmpty(delta))
        {
            await conversation.StreamDelta(handle.ReplyId, delta, ct);
        }
    }

    await conversation.CompleteReply(handle.ReplyId, ct: ct);
}
