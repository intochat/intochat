using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Apps;
using IntoChat.Testing;
using IntoChat.UI;
using IntoChat.Units;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Integration;

internal static class IntegrationTestHelpers
{
    public static async Task BefriendAsync(this Person person, Person other, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(other);
        ct.ThrowIfCancellationRequested();

        IntoChat.Code code;
        var personEdge = person.Services.GetRequiredService<CallerAuthority>();
        using (personEdge.EnterInProcess())
        using (personEdge.Enter(personEdge.RelayedPerson(person.Account, person.Account, person.Brain, new NeuronId(person.Brain, "settings", "default"))))
        {
            code = await person.Get<IFriends>(FriendsDefaults.Id(person.Brain.Value)).Mint().ConfigureAwait(false);
        }

        var otherEdge = other.Services.GetRequiredService<CallerAuthority>();
        using (otherEdge.EnterInProcess())
        using (otherEdge.Enter(otherEdge.RelayedPerson(other.Account, other.Account, other.Brain, new NeuronId(other.Brain, "settings", "default"))))
        {
            await other.Get<IFriends>(FriendsDefaults.Id(other.Brain.Value)).Redeem(code).ConfigureAwait(false);
        }
    }

    public static async Task UnfriendAsync(this Person person, Person other, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(other);
        ct.ThrowIfCancellationRequested();

        var personEdge = person.Services.GetRequiredService<CallerAuthority>();
        using (personEdge.EnterInProcess())
        using (personEdge.Enter(personEdge.RelayedPerson(person.Account, person.Account, person.Brain, new NeuronId(person.Brain, "settings", "default"))))
        {
            await person.Get<IFriends>(FriendsDefaults.Id(person.Brain.Value)).Unfriend(new AccountId(other.Account)).ConfigureAwait(false);
        }
    }

    public static async Task<TReply> AskThreadAsync<TReply>(
        IServiceProvider services,
        NeuronId threadId,
        Signal request,
        Caller? caller = null,
        CancellationToken ct = default) where TReply : Signal
    {
        using var scope = EnterCallerIfUnset(services, caller);
        return await ChatRuntimeDispatcher.AskNeuronAsync<TReply>(services, threadId, request, ct).ConfigureAwait(false);
    }

    public static async Task DispatchThreadAsync(
        IServiceProvider services,
        NeuronId threadId,
        Signal request,
        Caller? caller = null,
        CancellationToken ct = default)
    {
        using var scope = EnterCallerIfUnset(services, caller);
        _ = await ChatRuntimeDispatcher.DispatchAsync(services, threadId, request, ct).ConfigureAwait(false);
    }

    public static async Task<ConversationView> ReadThreadAsync(
        IServiceProvider services,
        NeuronId threadId,
        long? sinceRevision = null,
        Caller? caller = null,
        CancellationToken ct = default)
        => (await AskThreadAsync<ChatConversationSnapshot>(services, threadId, new ReadChatConversation(threadId.Key, sinceRevision), caller, ct).ConfigureAwait(false)).View;

    public static async Task<string?> SayThreadAsync(
        IServiceProvider services,
        NeuronId threadId,
        string text,
        Caller? caller = null,
        CancellationToken ct = default)
        => (await AskThreadAsync<ChatMessageSent>(
            services,
            ChatDefaults.ShelfId(threadId.Brain),
            new SendChatMessage(threadId.Key, text),
            caller,
            ct).ConfigureAwait(false)).RunId;

    public static Task StopThreadAsync(
        IServiceProvider services,
        NeuronId threadId,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, threadId, new StopChatTurn(threadId.Key), caller, ct);

    public static Task ConfigureThreadAsync(
        IServiceProvider services,
        NeuronId threadId,
        ThreadTrustPosture posture,
        ThreadKind kind,
        string? title = null,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, threadId, new ConfigureChatThread(threadId.Key, posture, kind, title), caller, ct);

    public static Task SeatAgentAsync(
        IServiceProvider services,
        NeuronId threadId,
        string agentId,
        AgentDefinition definition,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, threadId, new SeatChatAgent(threadId.Key, agentId, definition), caller, ct);

    public static Task InviteMembersAsync(
        IServiceProvider services,
        NeuronId threadId,
        AccountId friend,
        BrainId? friendBrain = null,
        Role role = Role.Editor,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, threadId, new InviteChatMembers(threadId.Key, [friend], friendBrain, role), caller, ct);

    public static Task LeaveThreadAsync(
        IServiceProvider services,
        NeuronId threadId,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, threadId, new ManageChatThread(threadId.Key, ChatThreadAction.Leave), caller, ct);

    public static Task PinScreenAsync(
        IServiceProvider services,
        NeuronId threadId,
        string screenType,
        string screenKey = "default",
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, threadId, new PinChatScreen(threadId.Key, screenType, screenKey), caller, ct);

    public static async Task<PublishedView> ActScreenAsync(
        IServiceProvider services,
        NeuronId threadId,
        string screenType,
        string screenKey,
        Command command,
        Caller? caller = null,
        CancellationToken ct = default)
        => (await AskThreadAsync<ChatPinnedScreenResult>(
            services,
            threadId,
            new ActOnChatPinnedScreen(threadId.Key, screenType, screenKey, command),
            caller,
            ct).ConfigureAwait(false)).View;

    public static Task PostNoteAsync(
        IServiceProvider services,
        NeuronId threadId,
        string text,
        string id,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, threadId, new PostChatNote(threadId.Key, text, id), caller, ct);

    public static Task DeleteMessageAsync(
        IServiceProvider services,
        NeuronId threadId,
        EntryId target,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, threadId, new DeleteChatMessage(threadId.Key, target.Value), caller, ct);

    public static Task HereAsync(
        IServiceProvider services,
        NeuronId threadId,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, threadId, new HeartbeatChatPresence(threadId.Key), caller, ct);

    public static Task OpenShelfThreadAsync(
        IServiceProvider services,
        BrainId brain,
        string id,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, ChatDefaults.ShelfId(brain), new ManageChatThread(id, ChatThreadAction.Open), caller, ct);

    public static async Task<NeuronId> CreateSharedRoomAsync(
        IServiceProvider services,
        BrainId brain,
        string title,
        ThreadKind kind,
        string? threadKey = null,
        bool? includeIno = null,
        Caller? caller = null,
        CancellationToken ct = default)
        => (await AskThreadAsync<ChatDirectoryThreadCreated>(
            services,
            ChatDefaults.ShelfId(brain),
            new CreateChatDirectoryThread(threadKey ?? string.Empty, title, ThreadTrustPosture.CrossBrainShared, kind, includeIno),
            caller,
            ct).ConfigureAwait(false)).Thread;

    public static Task<ChatDirectoryPage> ListShelfAsync(
        IServiceProvider services,
        BrainId brain,
        bool archived = false,
        Caller? caller = null,
        CancellationToken ct = default)
        => AskThreadAsync<ChatDirectoryPage>(services, ChatDefaults.ShelfId(brain), new ListChatDirectory(archived, 0, 100), caller, ct);

    public static async Task<ThreadEntry?> GetShelfEntryAsync(
        IServiceProvider services,
        BrainId brain,
        string id,
        Caller? caller = null,
        CancellationToken ct = default)
        => (await AskThreadAsync<ChatDirectoryEntrySnapshot>(services, ChatDefaults.ShelfId(brain), new ReadChatDirectoryEntry(id), caller, ct).ConfigureAwait(false)).Entry;

    public static Task LeaveShelfThreadAsync(
        IServiceProvider services,
        BrainId brain,
        NeuronId thread,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, ChatDefaults.ShelfId(brain), new ManageChatThread(Threads.EntryIdFor(brain, thread), ChatThreadAction.Leave), caller, ct);

    public static Task InvitedShelfAsync(
        IServiceProvider services,
        BrainId brain,
        NeuronId thread,
        string? title = null,
        ThreadKind? kind = null,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, ChatDefaults.ShelfId(brain), new RelayChatInvite(thread, title, kind), caller, ct);

    public static Task ChangedShelfAsync(
        IServiceProvider services,
        BrainId brain,
        NeuronId thread,
        long revision,
        string? preview = null,
        Caller? caller = null,
        CancellationToken ct = default)
        => DispatchThreadAsync(services, ChatDefaults.ShelfId(brain), new RelayChatRevisionChanged(thread, revision, preview), caller, ct);

    public static async Task<long> LastRevisionAsync(
        IServiceProvider services,
        BrainId brain,
        NeuronId thread,
        Caller? caller = null,
        CancellationToken ct = default)
        => (await AskThreadAsync<ChatLastRevisionSnapshot>(services, ChatDefaults.ShelfId(brain), new ReadChatLastRevision(thread), caller, ct).ConfigureAwait(false)).Revision;

    private static IDisposable? EnterCallerIfUnset(IServiceProvider services, Caller? caller)
    {
        if (caller is null) { return null; }
        var ambient = (ICallerAmbient?)services.GetService(typeof(ICallerAmbient));
        if (ambient?.Current is not null) { return null; }
        return (ambient as ICallerCarrier)?.Enter(caller);
    }
}
