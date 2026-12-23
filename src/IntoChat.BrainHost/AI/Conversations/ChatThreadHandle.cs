using DigitalBrain;
using IntoChat.Chat;
using IntoChat.Modules.AI.Models;

namespace IntoChat.Modules.AI.Conversations;

public readonly record struct ChatThreadHandle(IServiceProvider? Services, NeuronId Id)
{
    public string ThreadKey => Id.Key;

    public static ChatThreadHandle For(IServiceProvider? services, BrainId brain, ConversationId conversation)
        => new(services, ChatDefaults.ThreadId(brain, conversation));

    public static ChatThreadHandle For(IServiceProvider? services, BrainId brain, string threadKey)
        => new(services, ChatDefaults.ThreadId(brain, threadKey));

    public async Task<ConversationView> ReadAsync(long? since = null, CancellationToken ct = default)
        => (await ChatRuntimeDispatcher.AskNeuronAsync<ChatConversationSnapshot>(
            Services,
            Id,
            new ReadChatConversation(Id.Key, since),
            ct).ConfigureAwait(false)).View;

    public async Task<string?> SayAsync(string text, string? messageId = null, CancellationToken ct = default)
        => (await ChatRuntimeDispatcher.AskNeuronAsync<ChatMessageSent>(
            Services,
            ChatDefaults.ShelfId(Id.Brain),
            new SendChatMessage(Id.Key, text, ClientMessageId: messageId),
            ct).ConfigureAwait(false)).RunId;

    public Task StopAsync(CancellationToken ct = default)
        => ChatRuntimeDispatcher.DispatchAsync(Services, Id, new StopChatTurn(Id.Key), ct);

    public Task VoicedAsync(string heard, string reply, ModelId model, string exchangeId, CancellationToken ct = default)
        => ChatRuntimeDispatcher.DispatchAsync(Services, Id, new RecordChatVoiceExchange(Id.Key, heard, reply, model, exchangeId), ct);

    public Task PostCallSummaryAsync(CallSummaryDto summary, string postId, CancellationToken ct = default)
        => ChatRuntimeDispatcher.DispatchAsync(Services, Id, new PostChatCallSummary(Id.Key, summary, postId), ct);

    public Task NotifyCallActivityAsync(string roomId, bool active, bool videoEnabled, string? hostBrain = null, CancellationToken ct = default)
        => ChatRuntimeDispatcher.DispatchAsync(Services, Id, new NotifyChatCallActivity(Id.Key, roomId, active, videoEnabled, hostBrain), ct);

    public Task ConfigureAsync(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null, CancellationToken ct = default)
        => ChatRuntimeDispatcher.DispatchAsync(Services, Id, new ConfigureChatThread(Id.Key, posture, kind, title, leadAgentId), ct);

    public Task PostNoteAsync(string text, string postId, CancellationToken ct = default)
        => ChatRuntimeDispatcher.DispatchAsync(Services, Id, new PostChatNote(Id.Key, text, postId), ct);

    public Task PostReplyAsync(string agentHandle, string text, UiCardPayload[]? cards = null, CancellationToken ct = default)
        => ChatRuntimeDispatcher.DispatchAsync(Services, Id, new PostChatAssistantReply(Id.Key, agentHandle, text, cards), ct);
}
