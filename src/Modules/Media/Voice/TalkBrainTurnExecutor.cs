using IntoChat.OS.Host.Brains;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

internal static class TalkBrainTurnExecutor
{
    internal static async Task<string> ExecuteAsync(
        IConversation conversation,
        IIntoChatOSBrains brains,
        string brainId,
        string request,
        CancellationToken ct,
        Func<TalkTool, CancellationToken, Task>? onToolEvent = null,
        ILogger<ConversationChatClient>? chatLogger = null)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(brains);
        ArgumentException.ThrowIfNullOrWhiteSpace(request);

        var watch = brains.Open(brainId);
        using var chat = new ConversationChatClient(
            conversation,
            watch,
            onToolEvent is null ? null : (ev, token) => onToolEvent(new TalkTool(ev.Id, ev.Name, ev.Status, ev.Label), token),
            chatLogger);
        var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, request)], null, ct).ConfigureAwait(false);
        var text = response.Text?.Trim();
        return string.IsNullOrWhiteSpace(text) ? "Done." : text;
    }
}
