using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("chat.workspace-state")]
internal sealed record ChatWorkspaceState
{
    [Id(0)] public string ActiveThreadId { get; init; } = ChatWorkspaceDomain.MainThreadId;
    [Id(1)] public string[] ExpandedFolders { get; init; } = [];
    [Id(2)] public bool SidebarOpen { get; init; } = true;
}

/// <summary>
/// Headless DDD Chat workspace neuron (<c>chat.workspace/default</c>) replacing the legacy SDUI <c>InoApp</c>.
/// Stores only lean workspace UI preferences (<see cref="ChatWorkspaceState"/>; zero message duplication),
/// orchestrates <see cref="IThreadDirectory"/>, <see cref="IConversation"/>, <see cref="IFriends"/>, and
/// <see cref="IModelCatalog"/>, and publishes <see cref="ChatShelfChanged"/> signals on shelf/friend mutations.
/// </summary>
[Neuron(ChatWorkspaceDefaults.TypeName, State = "chat-workspace")]
[OwnerSurface]
internal sealed class ChatWorkspaceNeuron : Neuron<ChatWorkspaceState>, IChatWorkspace
{
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _typing = new(StringComparer.Ordinal);

    static ChatWorkspaceNeuron()
    {
        RuntimeProtocol.Register(ChatWorkspaceJsonContext.Default);
    }

    // Standalone desktop catalog bundle so InstalledAppsNeuron and LiveDesktopShell discover and launch Chat ("ino") at Dock 1.
    public static AppBundle Bundle { get; } = new(
        Name: ChatWorkspaceDefaults.AppName,
        Version: "4.0.0",
        Manifest: new AppManifest(
            Title: "Chat",
            Description: "Chat with @Ino, friends, DMs, encrypted rooms, and voice/video calls.",
            Operations: [],
            Settings: [],
            Slots: [],
            Requires: null,
            Icon: "message-square",
            Category: "Social",
            Dock: 1),
        Spec: string.Empty,
        Files: new Dictionary<string, string>(StringComparer.Ordinal),
        CompiledType: typeof(ChatWorkspaceNeuron).AssemblyQualifiedName);

    private IThreadDirectory Directory => Brain.Get<IThreadDirectory>(new NeuronId(Id.Brain, Threads.Type, IThreadDirectory.DefaultKey));
    private IFriends Friends => Brain.Get<IFriends>(FriendsDefaults.Id(Id.Brain.Value));
    private IUserSettings? OptionalUserSettings => Context.ClassOf("os.settings") is not null
        ? Brain.Get<IUserSettings>(new NeuronId(Id.Brain, "os.settings", "settings"))
        : null;
    private IModelCatalog? OptionalModelCatalog => Context.ClassOf("ai.models") is not null
        ? Brain.Get<IModelCatalog>(new NeuronId(Id.Brain, "ai.models", "main"))
        : null;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await Context.Wires.EnsureBrainWide(
            typeof(ThreadDirectoryChanged),
            typeof(FriendAdded),
            typeof(FriendRemoved),
            typeof(FriendRequestReceived),
            typeof(FriendsChanged));
    }

    [On]
    public Task On(ThreadDirectoryChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Publish(new ChatShelfChanged(changed.Action ?? "directory-changed", changed.Thread?.Key));
    }

    [On]
    public Task On(FriendAdded added)
    {
        ArgumentNullException.ThrowIfNull(added);
        return Publish(new ChatShelfChanged("friend-added", added.Account.Value));
    }

    [On]
    public Task On(FriendRemoved removed)
    {
        ArgumentNullException.ThrowIfNull(removed);
        return Publish(new ChatShelfChanged("friend-removed", removed.Account.Value));
    }

    [On]
    public Task On(FriendRequestReceived received)
    {
        ArgumentNullException.ThrowIfNull(received);
        return Publish(new ChatShelfChanged("friend-request-received", received.RequestId));
    }

    [On]
    public Task On(FriendsChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Publish(new ChatShelfChanged($"friends-{changed.Action}", changed.SubjectId));
    }

    // ── Read-Only Queries ───────────────────────────────────────────────────

    [ReadOnlyCall, Interleaves]
    public Task<ChatShelfDto> GetShelf(bool includeArchived = false, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceQueryService.GetShelfAsync(
            Id.Brain,
            State.ActiveThreadId,
            includeArchived,
            Context.Time.GetUtcNow(),
            ListThreadsAsync,
            CountPendingFriendRequestsAsync,
            ReadUserSettingsAsync,
            ReadModelCatalogAsync,
            ProbeActiveCallRoomAsync,
            GetLogger(),
            ct);
    }

    [ReadOnlyCall, Interleaves]
    public Task<ChatThreadPageDto> GetThread(string threadId, long sinceRevision = 0, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceQueryService.GetThreadAsync(
            Id.Brain,
            threadId,
            sinceRevision,
            Context.Time.GetUtcNow(),
            GetThreadEntryAsync,
            ReadConversationAsync,
            ProbeActiveCallRoomAsync,
            GetTypingMap,
            GetLogger(),
            ct);
    }

    [ReadOnlyCall, Interleaves]
    public Task<ChatPresenceMemberDto[]> GetPresence(string threadId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceQueryService.GetPresenceAsync(
            Id.Brain,
            threadId,
            Context.Time.GetUtcNow(),
            GetThreadEntryAsync,
            convId => ReadConversationAsync(convId, null),
            GetTypingMap,
            GetLogger(),
            ct);
    }

    // ── Commands ────────────────────────────────────────────────────────────

    public Task<ChatSendResultDto> SendMessage(
        string threadId,
        string text,
        ModelId? model = null,
        AttachmentRef[]? attachments = null,
        string? clientMessageId = null,
        string? replyToEntryId = null,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.SendMessageAsync(Host(), threadId, text, model, attachments, clientMessageId, replyToEntryId, ct);
    }

    public Task EditMessage(string threadId, string entryId, string text, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.EditMessageAsync(Host(), threadId, entryId, text, ct);
    }

    public Task DeleteMessage(string threadId, string entryId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.DeleteMessageAsync(Host(), threadId, entryId, ct);
    }

    public Task ReactMessage(string threadId, string entryId, string emoji, bool remove = false, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.ReactMessageAsync(Host(), threadId, entryId, emoji, remove, ct);
    }

    public Task StopRun(string threadId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.StopRunAsync(Host(), threadId, ct);
    }

    public Task<string> RegenerateReply(string threadId, string replyEntryId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.RegenerateReplyAsync(Host(), threadId, replyEntryId, ct);
    }

    public Task<ChatThreadSummaryDto> CreateInoSession(string? title = null, ModelId? model = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.CreateInoSessionAsync(Host(), title, model, ct);
    }

    public Task<ChatThreadSummaryDto> CreateDm(AccountId friendAccount, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.CreateDmAsync(Host(), friendAccount, ct);
    }

    public Task<ChatThreadSummaryDto> CreateRoom(string title, AccountId[] friendAccounts, bool includeAssistant = true, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.CreateRoomAsync(Host(), title, friendAccounts, includeAssistant, ct);
    }

    public Task<ChatThreadSummaryDto> OpenThread(string threadId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.OpenThreadAsync(Host(), threadId, ct);
    }

    public Task RenameThread(string threadId, string title, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.RenameThreadAsync(Host(), threadId, title, ct);
    }

    public Task ArchiveThread(string threadId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.ArchiveThreadAsync(Host(), threadId, ct);
    }

    public Task RestoreThread(string threadId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.RestoreThreadAsync(Host(), threadId, ct);
    }

    public Task<int> ClearTodaySessions(CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.ClearTodaySessionsAsync(Host(), ct);
    }

    public Task SetFavourite(string threadId, bool favourite, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.SetFavouriteAsync(Host(), threadId, favourite, ct);
    }

    public Task SetPinned(string threadId, bool pinned, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.SetPinnedAsync(Host(), threadId, pinned, ct);
    }

    public Task SetFolder(string threadId, string? folder, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.SetFolderAsync(Host(), threadId, folder, ct);
    }

    public Task MarkRead(string threadId, long revision, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.MarkReadAsync(Host(), threadId, revision, ct);
    }

    public Task LeaveThread(string threadId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.LeaveThreadAsync(Host(), threadId, ct);
    }

    public Task SelectModel(string threadId, ModelId model, bool makeDefault = false, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.SelectModelAsync(Host(), threadId, model, makeDefault, ct);
    }

    [Interleaves]
    public Task SetTyping(string threadId, bool isTyping, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.SetTypingAsync(Host(), threadId, isTyping, ct);
    }

    [Interleaves]
    public Task HeartbeatPresence(string threadId, CancellationToken ct = default)
    {
        RequireSameBrain();
        return ChatWorkspaceCommandService.HeartbeatPresenceAsync(Host(), threadId, ct);
    }

    // ── Private Host Wiring ─────────────────────────────────────────────────

    private ChatWorkspaceCommandHost Host() => new(
        OwnBrain: Id.Brain,
        OwnerAccount: Context.Caller?.For?.Account is { Length: > 0 } a ? a : Id.Brain.Value,
        UtcNow: Context.Time.GetUtcNow,
        Threads: () => Directory,
        Friends: () => Friends,
        UserSettings: () => OptionalUserSettings,
        Conversation: Brain.Get<IConversation>,
        SetActiveThreadAsync: SetActiveThreadAsync,
        EmitShelfChangedAsync: EmitShelfChangedAsync,
        RecordTyping: RecordTyping,
        Logger: GetLogger());

    private async Task SetActiveThreadAsync(string threadId)
    {
        if (string.Equals(State.ActiveThreadId, threadId, StringComparison.Ordinal))
        {
            return;
        }

        await Store(State with { ActiveThreadId = threadId });
    }

    private Task EmitShelfChangedAsync(string action, string? threadId)
        => Publish(new ChatShelfChanged(action, threadId));

    private void RecordTyping(string threadId, string account, bool isTyping)
    {
        if (!_typing.TryGetValue(threadId, out var map))
        {
            if (!isTyping) { return; }
            map = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
            _typing[threadId] = map;
        }

        if (isTyping)
        {
            map[account] = Context.Time.GetUtcNow();
        }
        else
        {
            map.Remove(account);
        }
    }

    private IReadOnlyDictionary<string, DateTimeOffset>? GetTypingMap(string threadId)
        => _typing.TryGetValue(threadId, out var map) ? map : null;

    private async Task<ThreadEntry[]> ListThreadsAsync(bool archived)
    {
        if (Context.ClassOf(Threads.Type) is null)
        {
            return [];
        }

        var page = await Directory.List(archived: archived, skip: 0, take: Threads.MaxPage);
        return page.Entries;
    }

    private async Task<ThreadEntry?> GetThreadEntryAsync(string threadId)
        => Context.ClassOf(Threads.Type) is null ? null : await Directory.Get(threadId);

    private Task<ConversationView> ReadConversationAsync(NeuronId convId, long? sinceRevision)
        => Brain.Get<IConversation>(convId).Read(sinceRevision);

    private async Task<int> CountPendingFriendRequestsAsync()
    {
        if (Context.ClassOf(FriendsDefaults.TypeName) is null)
        {
            return 0;
        }

        var incoming = await Friends.IncomingRequests();
        return incoming.Count(static r => r.Status == FriendRequestStatus.Pending);
    }

    private async Task<UserSettingsState?> ReadUserSettingsAsync()
        => OptionalUserSettings is { } s ? await s.Read() : null;

    private async Task<(ModelCard[] Cards, ModelAvailability[] Availability)> ReadModelCatalogAsync()
    {
        if (OptionalModelCatalog is not { } catalog)
        {
            return ([], []);
        }

        var cards = await catalog.List();
        var availability = await catalog.Availability();
        return (cards, availability);
    }

    private async Task<string?> ProbeActiveCallRoomAsync(string threadId)
    {
        if (Context.ClassOf(ICallRoom.Type) is null)
        {
            return null;
        }

        var roomId = $"call-{threadId}";
        var snapshot = await Brain.Get<ICallRoom>(ICallRoom.IdOf(Id.Brain, roomId)).GetSnapshotAsync();
        return snapshot is not null && snapshot.Participants.Length > 0 ? snapshot.RoomId : null;
    }
}
