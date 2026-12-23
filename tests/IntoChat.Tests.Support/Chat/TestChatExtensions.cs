using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Components;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.Units;

namespace IntoChat.Tests.Support.Chat;

public readonly record struct TestChatShelf(IServiceProvider Services, BrainId Brain, Caller? DefaultCaller = null)
{
    public NeuronId Id => ChatDefaults.ShelfId(Brain);

    public static TestChatShelf For(TestHost os, BrainId? brain = null) => new(os.Services, brain ?? os.Options.DefaultBrain);
    public static TestChatShelf For(INeuronRuntime runtime, BrainId? brain = null) => new(runtime.Services, brain ?? runtime.Brain);
    public static TestChatShelf For(Person person) => new(person.Services, person.Brain, person.Caller);

    private IDisposable? EnterCallerIfUnset()
    {
        if (DefaultCaller is null) { return null; }
        var ambient = (ICallerAmbient?)Services.GetService(typeof(ICallerAmbient));
        if (ambient?.Current is not null) { return null; }
        return (ambient as ICallerCarrier)?.Enter(DefaultCaller);
    }

    private async Task<TReply> AskAsync<TReply>(Signal req, CancellationToken ct = default) where TReply : Signal
    {
        using var scope = EnterCallerIfUnset();
        return await ChatRuntimeDispatcher.AskNeuronAsync<TReply>(Services, Id, req, ct);
    }

    private async Task DispatchAsync(Signal req, CancellationToken ct = default)
    {
        using var scope = EnterCallerIfUnset();
        _ = await ChatRuntimeDispatcher.DispatchAsync(Services, Id, req, ct);
    }

    public Task<ChatShelfDto> GetShelf(bool includeArchived = false) => GetShelf(includeArchived, CancellationToken.None);
    public async Task<ChatShelfDto> GetShelf(bool includeArchived, CancellationToken ct) => (await AskAsync<ChatShelfSnapshot>(new ReadChatShelf(includeArchived), ct)).Shelf;
    public Task<ChatShelfDto> GetShelf(CancellationToken ct) => GetShelf(false, ct);

    public Task<ChatThreadPageDto> GetThread(string threadId, long? sinceRevision = null) => GetThread(threadId, sinceRevision, CancellationToken.None);
    public async Task<ChatThreadPageDto> GetThread(string threadId, long? sinceRevision, CancellationToken ct) => (await AskAsync<ChatThreadSnapshot>(new ReadChatThread(threadId, sinceRevision ?? 0), ct)).Page;
    public Task<ChatThreadPageDto> GetThread(string threadId, CancellationToken ct) => GetThread(threadId, null, ct);

    public Task<ChatPresenceMemberDto[]> GetPresence(string threadId) => GetPresence(threadId, CancellationToken.None);
    public async Task<ChatPresenceMemberDto[]> GetPresence(string threadId, CancellationToken ct) => (await AskAsync<ChatPresenceSnapshot>(new ReadChatPresence(threadId), ct)).Members;

    public Task<ChatMessageSent> SendMessage(
        string threadId, string text, ModelId? model = null, AttachmentRef[]? attachments = null,
        string? clientMessageId = null, string? replyToEntryId = null, bool startTurn = true)
        => AskAsync<ChatMessageSent>(new SendChatMessage(threadId, text, model, attachments, clientMessageId, replyToEntryId, StartTurn: startTurn));

    public Task<ChatMessageSent> SendMessage(
        string threadId, string text, CancellationToken ct, ModelId? model = null, AttachmentRef[]? attachments = null,
        string? clientMessageId = null, string? replyToEntryId = null, bool startTurn = true)
        => AskAsync<ChatMessageSent>(new SendChatMessage(threadId, text, model, attachments, clientMessageId, replyToEntryId, StartTurn: startTurn), ct);

    public Task<ChatThreadSummaryDto> CreateInoSession(string? title = null, ModelId? model = null) => CreateInoSession(title, model, CancellationToken.None);
    public async Task<ChatThreadSummaryDto> CreateInoSession(string? title, ModelId? model, CancellationToken ct) => (await AskAsync<ChatThreadResult>(new CreateChatSession(title, model), ct)).Thread;
    public Task<ChatThreadSummaryDto> CreateInoSession(string? title, CancellationToken ct) => CreateInoSession(title, null, ct);

    public Task<ChatThreadSummaryDto> CreateRoom(string title, AccountId[] members, bool includeAssistant = false) => CreateRoom(title, members, includeAssistant, CancellationToken.None);
    public async Task<ChatThreadSummaryDto> CreateRoom(string title, AccountId[] members, bool includeAssistant, CancellationToken ct) => (await AskAsync<ChatThreadResult>(new CreateChatRoom(title, members, includeAssistant), ct)).Thread;
    public Task<ChatThreadSummaryDto> CreateRoom(string title, AccountId[] members, CancellationToken ct, bool includeAssistant = false) => CreateRoom(title, members, includeAssistant, ct);

    public Task SelectModel(string threadId, ModelId model, bool makeDefault = false) => SelectModel(threadId, model, makeDefault, CancellationToken.None);
    public Task SelectModel(string threadId, ModelId model, bool makeDefault, CancellationToken ct) => DispatchAsync(new ManageChatThread(threadId, ChatThreadAction.SelectModel, Value: model.Value, Flag: makeDefault), ct);

    public Task SetPinned(string threadId, bool pinned) => SetPinned(threadId, pinned, CancellationToken.None);
    public Task SetPinned(string threadId, bool pinned, CancellationToken ct) => DispatchAsync(new ManageChatThread(threadId, ChatThreadAction.SetPinned, Flag: pinned), ct);

    public Task SetFavourite(string threadId, bool favourite) => DispatchAsync(new ManageChatThread(threadId, ChatThreadAction.SetFavourite, Flag: favourite));
    public Task SetFolder(string threadId, string? folder) => DispatchAsync(new ManageChatThread(threadId, ChatThreadAction.SetFolder, Value: folder));
    public Task MarkRead(string threadId, long revision) => DispatchAsync(new ManageChatThread(threadId, ChatThreadAction.MarkRead, Revision: revision));

    public Task<int> ClearTodaySessions() => ClearTodaySessions(CancellationToken.None);
    public async Task<int> ClearTodaySessions(CancellationToken ct) => (await AskAsync<ChatAck>(new ManageChatThread(ChatDefaults.MainThreadId, ChatThreadAction.ClearToday), ct)).Count;

    public Task SetTyping(string threadId, bool isTyping) => SetTyping(threadId, isTyping, CancellationToken.None);
    public Task SetTyping(string threadId, bool isTyping, CancellationToken ct) => DispatchAsync(new SetChatTyping(threadId, isTyping), ct);

    public Task HeartbeatPresence(string threadId) => HeartbeatPresence(threadId, CancellationToken.None);
    public Task HeartbeatPresence(string threadId, CancellationToken ct) => DispatchAsync(new HeartbeatChatPresence(threadId), ct);

    public Task ReactMessage(string threadId, string entryId, string emoji, bool remove = false) => DispatchAsync(new ReactChatMessage(threadId, entryId, emoji, remove));

    public async Task<ThreadEntry> Open(string id)
    {
        await DispatchAsync(new ManageChatThread(id, ChatThreadAction.Open));
        return (await Get(id))!;
    }

    public async Task<string?> Current() => (await List(archived: false)).Current;
    public Task<ChatDirectoryPage> List(bool archived = false, int skip = 0, int take = 100, ThreadKind? kind = null) => AskAsync<ChatDirectoryPage>(new ListChatDirectory(archived, skip, take, kind));
    public async Task<ThreadEntry?> Get(string id) => (await AskAsync<ChatDirectoryEntrySnapshot>(new ReadChatDirectoryEntry(id))).Entry;

    public async Task<ThreadEntry> Create(string id, string title, ThreadTrustPosture posture = ThreadTrustPosture.OwnerTrusted, ThreadKind kind = ThreadKind.DirectAssistant)
        => (await AskAsync<ChatDirectoryThreadCreated>(new CreateChatDirectoryThread(id, title, posture, kind))).Entry;

    public async Task<NeuronId> CreateShared(string title, ThreadKind kind, string? threadKey = null, bool? includeIno = null)
        => (await AskAsync<ChatDirectoryThreadCreated>(new CreateChatDirectoryThread(threadKey ?? string.Empty, title, ThreadTrustPosture.CrossBrainShared, kind, includeIno))).Thread;

    public Task Touch(string id, string? firstMessage = null, string? latestLine = null)
        => DispatchAsync(new ConversationChanged(ConversationId.Parse(id), 1) { ActivityText = firstMessage, LatestLine = latestLine });

    public Task Archive(string id) => DispatchAsync(new ManageChatThread(id, ChatThreadAction.Archive));
    public Task Leave(NeuronId thread) => DispatchAsync(new ManageChatThread(Threads.EntryIdFor(Brain, thread), ChatThreadAction.Leave));
    public Task Invited(NeuronId thread, string? title = null, ThreadKind? kind = null) => DispatchAsync(new RelayChatInvite(thread, title, kind));
    public Task Changed(NeuronId thread, long revision, string? preview = null) => DispatchAsync(new RelayChatRevisionChanged(thread, revision, preview));
    public async Task<long> LastRevision(NeuronId thread) => (await AskAsync<ChatLastRevisionSnapshot>(new ReadChatLastRevision(thread))).Revision;
}

public readonly record struct TestChatThread(IServiceProvider Services, NeuronId Id, Caller? DefaultCaller = null)
{
    public string Key => Id.Key;

    public static TestChatThread For(TestHost os, NeuronId id) => new(os.Services, id);
    public static TestChatThread For(TestHost os, string key, BrainId? brain = null) => new(os.Services, ChatDefaults.ThreadId(brain ?? os.Options.DefaultBrain, key));
    public static TestChatThread For(INeuronRuntime runtime, NeuronId id) => new(runtime.Services, id);
    public static TestChatThread For(INeuronRuntime runtime, string key, BrainId? brain = null) => new(runtime.Services, ChatDefaults.ThreadId(brain ?? runtime.Brain, key));
    public static TestChatThread For(Person person, NeuronId id) => new(person.Services, id, person.Caller);
    public static TestChatThread For(Person person, string key) => new(person.Services, ChatDefaults.ThreadId(person.Brain, key), person.Caller);

    private IDisposable? EnterCallerIfUnset()
    {
        if (DefaultCaller is null) { return null; }
        var ambient = (ICallerAmbient?)Services.GetService(typeof(ICallerAmbient));
        if (ambient?.Current is not null) { return null; }
        return (ambient as ICallerCarrier)?.Enter(DefaultCaller);
    }

    private async Task<TReply> AskAsync<TReply>(Signal req, CancellationToken ct = default) where TReply : Signal
    {
        using var scope = EnterCallerIfUnset();
        return await ChatRuntimeDispatcher.AskNeuronAsync<TReply>(Services, Id, req, ct);
    }

    private async Task DispatchAsync(Signal req, CancellationToken ct = default)
    {
        using var scope = EnterCallerIfUnset();
        _ = await ChatRuntimeDispatcher.DispatchAsync(Services, Id, req, ct);
    }

    public Task<ConversationView> Read(long? sinceRevision = null) => Read(sinceRevision, CancellationToken.None);
    public Task<ConversationView> Read(CancellationToken ct) => Read(null, ct);
    public async Task<ConversationView> Read(long? sinceRevision, CancellationToken ct) => (await AskAsync<ChatConversationSnapshot>(new ReadChatConversation(Key, sinceRevision), ct)).View;

    public Task<AgentDefinition?> ReadSeatedAgent(string agentId) => ReadSeatedAgent(agentId, CancellationToken.None);
    public async Task<AgentDefinition?> ReadSeatedAgent(string agentId, CancellationToken ct) => (await AskAsync<ChatSeatedAgentSnapshot>(new ReadChatSeatedAgent(Key, agentId), ct)).Definition;

    public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null)
        => DispatchAsync(new ConfigureChatThread(Key, posture, kind, title, leadAgentId));

    public Task Seat(string agentId, AgentDefinition definition) => Seat(agentId, definition, CancellationToken.None);
    public Task Seat(string agentId, AgentDefinition definition, CancellationToken ct) => DispatchAsync(new SeatChatAgent(Key, agentId, definition), ct);

    public async Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null, bool startTurn = true)
        => (await AskAsync<ChatMessageSent>(new SendChatMessage(Key, text, model, attachments, messageId, replyTo?.Value, StartTurn: startTurn))).RunId;

    public async Task<string?> Say(string text, CancellationToken ct, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null, bool startTurn = true)
        => (await AskAsync<ChatMessageSent>(new SendChatMessage(Key, text, model, attachments, messageId, replyTo?.Value, StartTurn: startTurn), ct)).RunId;

    public async Task<Said> PostUserMessage(string text, string? clientMessageId = null, bool startTurn = false)
    {
        var sent = await AskAsync<ChatMessageSent>(new SendChatMessage(Key, text, ClientMessageId: clientMessageId, StartTurn: startTurn));
        var view = await Read();
        return view.Entries.OfType<Said>().Last(s => sent.EntryId is null || s.Id == sent.EntryId.Value);
    }

    public Task<Said> PostReply(string agentHandle, string text, UiCardPayload[]? cards = null) => PostReply(agentHandle, text, cards, CancellationToken.None);
    public Task<Said> PostReply(string agentHandle, string text, CancellationToken ct, UiCardPayload[]? cards = null) => PostReply(agentHandle, text, cards, ct);
    public async Task<Said> PostReply(string agentHandle, string text, UiCardPayload[]? cards, CancellationToken ct)
    {
        await DispatchAsync(new PostChatAssistantReply(Key, agentHandle, text, cards), ct);
        var view = await Read(null, ct);
        return view.Entries.OfType<Said>().Last(static s => s.By is Participant.Assistant);
    }

    public Task Stop() => Stop(CancellationToken.None);
    public Task Stop(CancellationToken ct) => DispatchAsync(new StopChatTurn(Key), ct);

    public Task Post(string text, string id, Visibility visibility = Visibility.Everyone, string? runId = null) => DispatchAsync(new PostChatNote(Key, text, id, visibility, runId));
    public Task PostCallSummary(CallSummaryDto summary, string postId) => PostCallSummary(summary, postId, CancellationToken.None);
    public Task PostCallSummary(CallSummaryDto summary, string postId, CancellationToken ct) => DispatchAsync(new PostChatCallSummary(Key, summary, postId), ct);

    public Task SetTyping(bool isTyping) => SetTyping(isTyping, CancellationToken.None);
    public Task SetTyping(bool isTyping, CancellationToken ct) => DispatchAsync(new SetChatTyping(Key, isTyping), ct);

    public Task Here() => DispatchAsync(new HeartbeatChatPresence(Key));
    public Task Leave() => DispatchAsync(new ManageChatThread(Key, ChatThreadAction.Leave));
    public Task Invite(AccountId friend, BrainId? friendBrain = null, Role role = Role.Editor) => DispatchAsync(new InviteChatMembers(Key, [friend], friendBrain, role));
    public Task RemoveMember(AccountId account) => DispatchAsync(new RemoveChatMember(Key, account));
    public Task Pin(string screenType, string screenKey = "default") => DispatchAsync(new PinChatScreen(Key, screenType, screenKey));
    public async Task<PublishedView> Act(string screenType, string screenKey, Command command) => (await AskAsync<ChatPinnedScreenResult>(new ActOnChatPinnedScreen(Key, screenType, screenKey, command))).View;
    public Task React(EntryId target, string emoji, bool remove = false) => DispatchAsync(new ReactChatMessage(Key, target.Value, emoji, remove));
    public Task Edit(EntryId target, string text) => DispatchAsync(new EditChatMessage(Key, target.Value, text));
    public Task Delete(EntryId target) => DispatchAsync(new DeleteChatMessage(Key, target.Value));

    public Task<ReplyHandle> BeginReply(string agentHandle, string? inReplyToId = null) => BeginReply(agentHandle, inReplyToId, CancellationToken.None);
    public async Task<ReplyHandle> BeginReply(string agentHandle, string? inReplyToId, CancellationToken ct) => (await AskAsync<ChatReplyStarted>(new BeginChatReply(Key, agentHandle, inReplyToId), ct)).Handle;

    public async Task<TurnSlice> BeginTurnSlice(string agentHandle, string? inReplyToId = null) => (await AskAsync<TurnSliceInternal>(new BeginTurnSliceInternal(agentHandle, inReplyToId))).Slice;
    public Task AppendCompactionCheckpoint(string agentHandle, EntryId upTo, string summaryMarkdown) => DispatchAsync(new AppendCompactionInternal(agentHandle, upTo, summaryMarkdown));
    public Task StreamDelta(string replyId, string textDelta) => DispatchAsync(new StreamChatDelta(Key, replyId, textDelta));
    public Task CompleteReply(string replyId, UiCardPayload[]? cards = null, string? singleTool = null, string? modelId = null) => DispatchAsync(new CompleteChatReply(Key, replyId, cards, singleTool, modelId));
    public Task FailReply(string replyId, string error) => DispatchAsync(new FailChatReply(Key, replyId, error));
    public Task AttachGiReceipt(string replyId, GiTurnReceipt receipt) => DispatchAsync(new AttachGiReceiptInternal(replyId, receipt));
}
