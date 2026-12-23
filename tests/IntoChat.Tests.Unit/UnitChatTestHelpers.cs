using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit;

internal static class UnitChatTestHelpers
{
    public static Task<TReply> AskAsync<TReply>(TestHost os, NeuronId target, Signal request, CancellationToken ct = default)
        where TReply : Signal
        => ChatRuntimeDispatcher.AskNeuronAsync<TReply>(os.Services, target, request, ct);

    public static Task DispatchAsync(TestHost os, NeuronId target, Signal request, CancellationToken ct = default)
        => ChatRuntimeDispatcher.DispatchAsync(os.Services, target, request, ct);

    public static async Task<ConversationView> ReadThreadAsync(TestHost os, NeuronId threadId, long? sinceRevision = null, CancellationToken ct = default)
        => (await AskAsync<ChatConversationSnapshot>(os, threadId, new ReadChatConversation(threadId.Key, sinceRevision), ct)).View;

    public static Task ConfigureThreadAsync(
        TestHost os,
        NeuronId threadId,
        ThreadTrustPosture posture,
        ThreadKind kind,
        string? title = null,
        string? leadAgentId = null,
        CancellationToken ct = default)
        => DispatchAsync(os, threadId, new ConfigureChatThread(threadId.Key, posture, kind, title, leadAgentId), ct);

    public static async Task<string?> SayThreadAsync(
        TestHost os,
        NeuronId threadId,
        string text,
        bool startTurn = true,
        string? clientMessageId = null,
        CancellationToken ct = default)
        => (await AskAsync<ChatMessageSent>(
            os,
            threadId,
            new SendChatMessage(threadId.Key, text, ClientMessageId: clientMessageId, AutoSeatAssistant: false, StartTurn: startTurn),
            ct)).RunId;

    public static Task StopThreadAsync(TestHost os, NeuronId threadId, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new StopChatTurn(threadId.Key), ct);

    public static async Task<ReplyHandle> BeginReplyAsync(
        TestHost os,
        NeuronId threadId,
        string agentHandle,
        string? inReplyToId = null,
        CancellationToken ct = default)
        => (await AskAsync<ChatReplyStarted>(os, threadId, new BeginChatReply(threadId.Key, agentHandle, inReplyToId), ct)).Handle;

    public static Task StreamDeltaAsync(TestHost os, NeuronId threadId, string replyId, string textDelta, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new StreamChatDelta(threadId.Key, replyId, textDelta), ct);

    public static Task CompleteReplyAsync(TestHost os, NeuronId threadId, string replyId, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new CompleteChatReply(threadId.Key, replyId), ct);

    public static Task FailReplyAsync(TestHost os, NeuronId threadId, string replyId, string error, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new FailChatReply(threadId.Key, replyId, error), ct);

    public static Task PostNoteAsync(TestHost os, NeuronId threadId, string text, string id, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new PostChatNote(threadId.Key, text, id), ct);

    public static Task PostReplyAsync(TestHost os, NeuronId threadId, string agentHandle, string text, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new PostChatAssistantReply(threadId.Key, agentHandle, text), ct);

    public static Task PostCallSummaryAsync(TestHost os, NeuronId threadId, CallSummaryDto summary, string postId, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new PostChatCallSummary(threadId.Key, summary, postId), ct);

    public static Task SetThreadTypingAsync(TestHost os, NeuronId threadId, bool isTyping, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new SetChatTyping(threadId.Key, isTyping), ct);

    public static Task ReactMessageAsync(TestHost os, NeuronId threadId, string entryId, string emoji, bool remove = false, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new ReactChatMessage(threadId.Key, entryId, emoji, remove), ct);

    public static Task SeatAgentAsync(TestHost os, NeuronId threadId, string agentId, AgentDefinition definition, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new SeatChatAgent(threadId.Key, agentId, definition), ct);

    public static async Task<AgentDefinition?> ReadSeatedAgentAsync(TestHost os, NeuronId threadId, string agentId, CancellationToken ct = default)
        => (await AskAsync<ChatSeatedAgentSnapshot>(os, threadId, new ReadChatSeatedAgent(threadId.Key, agentId), ct)).Definition;

    public static Task AttachGiReceiptAsync(TestHost os, NeuronId threadId, string replyId, GiTurnReceipt receipt, CancellationToken ct = default)
        => DispatchAsync(os, threadId, new AttachGiReceiptInternal(replyId, receipt), ct);

    public static async Task<ChatShelfDto> GetShelfAsync(TestHost os, BrainId brain, bool includeArchived = false, CancellationToken ct = default)
        => (await AskAsync<ChatShelfSnapshot>(os, ChatDefaults.ShelfId(brain), new ReadChatShelf(includeArchived), ct)).Shelf;

    public static async Task<ChatThreadSummaryDto> CreateSessionAsync(TestHost os, BrainId brain, string? title = null, ModelId? model = null, CancellationToken ct = default)
        => (await AskAsync<ChatThreadResult>(os, ChatDefaults.ShelfId(brain), new CreateChatSession(title, model), ct)).Thread;

    public static async Task<ChatThreadSummaryDto> CreateRoomAsync(
        TestHost os,
        BrainId brain,
        string title,
        AccountId[] friends,
        bool includeAssistant = true,
        CancellationToken ct = default)
        => (await AskAsync<ChatThreadResult>(os, ChatDefaults.ShelfId(brain), new CreateChatRoom(title, friends, includeAssistant), ct)).Thread;

    public static async Task<ChatMessageSent> SendShelfMessageAsync(
        TestHost os,
        BrainId brain,
        string threadId,
        string text,
        ModelId? model = null,
        AttachmentRef[]? attachments = null,
        string? clientMessageId = null,
        string? replyToEntryId = null,
        CancellationToken ct = default)
        => await AskAsync<ChatMessageSent>(
            os,
            ChatDefaults.ShelfId(brain),
            new SendChatMessage(threadId, text, model, attachments, clientMessageId, replyToEntryId),
            ct);

    public static async Task<ChatThreadPageDto> GetShelfThreadAsync(TestHost os, BrainId brain, string threadId, long sinceRevision = 0, CancellationToken ct = default)
        => (await AskAsync<ChatThreadSnapshot>(os, ChatDefaults.ShelfId(brain), new ReadChatThread(threadId, sinceRevision), ct)).Page;

    public static async Task<ChatPresenceMemberDto[]> GetShelfPresenceAsync(TestHost os, BrainId brain, string threadId, CancellationToken ct = default)
        => (await AskAsync<ChatPresenceSnapshot>(os, ChatDefaults.ShelfId(brain), new ReadChatPresence(threadId), ct)).Members;

    public static Task SetShelfTypingAsync(TestHost os, BrainId brain, string threadId, bool isTyping, CancellationToken ct = default)
        => DispatchAsync(os, ChatDefaults.ShelfId(brain), new SetChatTyping(threadId, isTyping), ct);

    public static Task HeartbeatPresenceAsync(TestHost os, BrainId brain, string threadId, CancellationToken ct = default)
        => DispatchAsync(os, ChatDefaults.ShelfId(brain), new HeartbeatChatPresence(threadId), ct);

    public static Task SelectModelAsync(TestHost os, BrainId brain, string threadId, ModelId model, bool makeDefault, CancellationToken ct = default)
        => DispatchAsync(os, ChatDefaults.ShelfId(brain), new ManageChatThread(threadId, ChatThreadAction.SelectModel, Value: model.Value, Flag: makeDefault), ct);

    public static async Task<int> ClearTodaySessionsAsync(TestHost os, BrainId brain, CancellationToken ct = default)
        => (await AskAsync<ChatAck>(os, ChatDefaults.ShelfId(brain), new ManageChatThread(ChatDefaults.MainThreadId, ChatThreadAction.ClearToday), ct)).Count;

    public static async Task<ThreadEntry> OpenShelfAsync(TestHost os, BrainId brain, string id, CancellationToken ct = default)
    {
        _ = await AskAsync<ChatThreadResult>(os, ChatDefaults.ShelfId(brain), new ManageChatThread(id, ChatThreadAction.Open), ct);
        return (await GetShelfEntryAsync(os, brain, id, ct))!;
    }

    public static async Task<string?> CurrentShelfAsync(TestHost os, BrainId brain, CancellationToken ct = default)
        => (await AskAsync<ChatDirectoryPage>(os, ChatDefaults.ShelfId(brain), new ListChatDirectory(), ct)).Current;

    public static Task TouchShelfAsync(TestHost os, BrainId brain, string id, string? firstMessage, CancellationToken ct = default)
        => DispatchAsync(os, ChatDefaults.ShelfId(brain), new ConversationChanged(ConversationId.Parse(id), 1) { ActivityText = firstMessage }, ct);

    public static async Task<ThreadEntry?> GetShelfEntryAsync(TestHost os, BrainId brain, string id, CancellationToken ct = default)
        => (await AskAsync<ChatDirectoryEntrySnapshot>(os, ChatDefaults.ShelfId(brain), new ReadChatDirectoryEntry(id), ct)).Entry;

    public static Task<ChatDirectoryPage> ListShelfAsync(TestHost os, BrainId brain, bool archived = false, CancellationToken ct = default)
        => AskAsync<ChatDirectoryPage>(os, ChatDefaults.ShelfId(brain), new ListChatDirectory(archived), ct);

    public static async Task<ThreadEntry> CreateDirectoryThreadAsync(
        TestHost os,
        BrainId brain,
        string id,
        string title,
        ThreadTrustPosture posture = ThreadTrustPosture.OwnerTrusted,
        ThreadKind kind = ThreadKind.DirectAssistant,
        CancellationToken ct = default)
        => (await AskAsync<ChatDirectoryThreadCreated>(os, ChatDefaults.ShelfId(brain), new CreateChatDirectoryThread(id, title, posture, kind), ct)).Entry;

    public static Task ChangedShelfAsync(TestHost os, BrainId brain, NeuronId thread, long revision, string? preview = null, CancellationToken ct = default)
        => DispatchAsync(os, ChatDefaults.ShelfId(brain), new RelayChatRevisionChanged(thread, revision, preview), ct);

    public static Task ManageShelfAsync(TestHost os, BrainId brain, string threadId, ChatThreadAction action, string? value = null, bool flag = false, long revision = 0, CancellationToken ct = default)
        => DispatchAsync(os, ChatDefaults.ShelfId(brain), new ManageChatThread(threadId, action, value, flag, revision), ct);

    public static Task ReactShelfMessageAsync(TestHost os, BrainId brain, string threadId, string entryId, string emoji, bool remove = false, CancellationToken ct = default)
        => DispatchAsync(os, ChatDefaults.ShelfId(brain), new ReactChatMessage(threadId, entryId, emoji, remove), ct);
}
