using DigitalBrain;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Flutter.Workspace;

string[] toolContracts = [IWorkspace.Type, "ai.memory", "artcraft.studio"];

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

    try
    {
        _ = Brain.Get<IWorkspace>(IWorkspace.DefaultKey);
        _ = Brain.Get<IMemory>();
        _ = Brain.Get<IArtCraftStudio>(IArtCraftStudio.StudioKey);

        await foreach (var delta in llm.StreamTurn(
            requested.Text,
            requested.SystemContext,
            toolContracts,
            conversationKey,
            model,
            includeOpenAppOperations: true,
            ct))
        {
            if (!string.IsNullOrEmpty(delta))
            {
                await conversation.StreamDelta(handle.ReplyId, delta, ct);
            }
        }
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        await conversation.StreamDelta(handle.ReplyId, $"⚠️ {ex.Message}", ct);
    }

    await conversation.CompleteReply(handle.ReplyId, ct: ct);
}
