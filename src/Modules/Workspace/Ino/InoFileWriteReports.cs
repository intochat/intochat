using DigitalBrain.Operations;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.Apps;

internal static class InoFileWriteReports
{
    internal static string Outcome(InoFileWrite write, OperationResult result) => result switch
    {
        OperationResult.Succeeded => $"Created {write.Name} in {write.Folder}.",
        OperationResult.Failed { Code: "declined" or "expired" } failed => $"Did not create {write.Name}: {failed.Message}",
        OperationResult.Failed failed => $"Could not create {write.Name}: {failed.Message}",
        OperationResult.Cancelled => $"Did not create {write.Name}: the request was cancelled.",
        _ => $"The request to create {write.Name} ended.",
    };

    internal static (InoFilesState Next, string Outcome)? Settle(InoFilesState state, OperationDone done)
    {
        var index = Array.FindIndex(state.Writes, item => item.Operation == done.Operation.Value && item.Outcome is null);
        if (index < 0) { return null; }
        var outcome = Outcome(state.Writes[index], done.Result);
        var writes = state.Writes.ToArray();
        writes[index] = writes[index] with { Outcome = outcome };
        return (state with { Writes = writes }, outcome);
    }

    internal static InoFileWrite[] Unposted(InoFilesState state)
        => [.. state.Writes.Where(item => item.Outcome is not null && item.Conversation.Length > 0)];

    internal static string AgentKey(string brain, string conversation)
        => conversation.StartsWith(brain + "/", StringComparison.Ordinal) ? conversation[(brain.Length + 1)..] : conversation;

    internal static string ConversationKey(string brain, string conversation)
    {
        var key = AgentKey(brain, conversation).Trim();
        const string typedPrefix = IConversation.Type + "/";
        if (key.StartsWith(typedPrefix, StringComparison.Ordinal)) { key = key[typedPrefix.Length..]; }
        if (key.StartsWith("conversations/", StringComparison.Ordinal)) { return key; }

        const string legacyPrefix = "ino/conversations/";
        if (key.StartsWith(legacyPrefix, StringComparison.Ordinal)) { key = key[legacyPrefix.Length..]; }
        return ConversationId.TryParse(key, out var id) ? IConversation.KeyOf(id) : key;
    }
}
