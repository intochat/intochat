using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("chat.workspace-state")]
internal sealed record ChatWorkspaceState
{
    [Id(0)] public string ActiveThreadId { get; init; } = ChatWorkspaceDomain.MainThreadId;
}

/// <summary>
/// Headless DDD Chat workspace neuron (<c>chat.workspace/default</c>) replacing the legacy SDUI <c>InoApp</c>.
/// Stores only lean workspace UI preferences (<see cref="ChatWorkspaceState"/>; zero message duplication),
/// orchestrates <see cref="IThreadDirectory"/>, <see cref="IConversation"/>, <see cref="IFriends"/>, and
/// <see cref="IModelCatalog"/>, and publishes <see cref="ChatShelfChanged"/> signals on shelf/friend mutations.
/// </summary>
[Neuron(ChatWorkspaceDefaults.TypeName, State = "chat-workspace")]
[OwnerSurface]
internal sealed class ChatWorkspaceNeuron(
    ILogger<ChatWorkspaceNeuron> logger,
    IServiceProvider? services = null)
    : Neuron<ChatWorkspaceState>, IChatWorkspace
{
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _typing = new(StringComparer.Ordinal);
    private bool _defaultBehaviorsEnsured;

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
    private IProfile? OptionalProfile => Context.ClassOf("os.profile") is not null
        ? Brain.Get<IProfile>(new NeuronId(Id.Brain, "os.profile", "profile"))
        : null;
    private string ViewerAccount =>
        Context.Caller?.For?.Account is { Length: > 0 } a ? a
        : (Context.Caller?.For?.Principal is { Length: > 0 } p ? p : Id.Brain.Value);
    private string? ViewerPrincipal =>
        Context.Caller?.For?.Principal is { Length: > 0 } p ? p : null;
    private IModelCatalog? OptionalModelCatalog => Context.ClassOf("ai.models") is not null
        ? Brain.Get<IModelCatalog>(new NeuronId(Id.Brain, "ai.models", "main"))
        : null;
    private IResonanceField? OptionalResonanceField => Context.ClassOf("ai.resonance") is not null
        ? Brain.Get<IResonanceField>(new NeuronId(Id.Brain, "ai.resonance", IResonanceField.DefaultKey))
        : null;
    private IBrainMemory? OptionalBrainMemory => Context.ClassOf(IBrainMemory.NeuronType) is not null
        ? Brain.Get<IBrainMemory>(new NeuronId(Id.Brain, IBrainMemory.NeuronType, IBrainMemory.DefaultKey))
        : null;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await Context.Wires.EnsureBrainWide(
            typeof(ThreadDirectoryChanged),
            typeof(ThreadRevisionChanged),
            typeof(FriendAdded),
            typeof(FriendRemoved),
            typeof(FriendRequestReceived),
            typeof(FriendsChanged),
            typeof(CallRoomStateChanged));
        await EnsureDefaultBehaviorsMountedIfPresentAsync(cancellationToken);
    }

    private async Task EnsureDefaultBehaviorsMountedIfPresentAsync(CancellationToken ct)
    {
        if (_defaultBehaviorsEnsured
            || Context.ClassOf("behavior.host") is null
            || services?.GetService<IDefaultBehaviorSeeder>() is not { } seeder)
        {
            return;
        }

        if (Context.Caller is { } caller && IntoChat.OS.Modules.Identity.Contracts.Accounts.GuestSurface.Is(caller))
        {
            return;
        }

        try
        {
            using var kernelScope = Context.Caller is { Actor: not (Actor.Person or Actor.Kernel) } activeCaller && activeCaller.Brain == Id.Brain
                ? services.GetService<EdgeAuthority>()?.EnterKernel(Id.Brain)
                : null;
            var host = Brain.Get<IBehaviorHost>(new NeuronId(Id.Brain, "behavior.host", IBehaviorHost.DefaultKey));
            Func<string, IntoChat.OS.Modules.Behaviors.ISkill?>? skillResolver = Context.ClassOf("workspace.skill") is not null
                ? skillId => Brain.Get<IntoChat.OS.Modules.Behaviors.ISkill>(new NeuronId(Id.Brain, "workspace.skill", IScriptCursor.Name(skillId)))
                : null;
            await seeder.EnsureMountedAsync(host, ct, skillResolver);
            _defaultBehaviorsEnsured = true;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning(error, "Default Ino C# behavior mounting skipped during ChatWorkspaceNeuron activation.");
        }
    }

    [On]
    public Task On(ThreadDirectoryChanged c) =>
        Publish(new ChatShelfChanged(
            c?.Action ?? "directory-changed",
            c?.Thread is { } t ? Threads.EntryIdFor(Id.Brain, t) : null));
    [On]
    public Task On(ThreadRevisionChanged c) =>
        Publish(new ChatShelfChanged(
            "thread-revision-changed",
            c is null ? null : Threads.EntryIdFor(Id.Brain, c.Thread)));
    [On] public Task On(FriendAdded a) => Publish(new ChatShelfChanged("friend-added", (a ?? throw new ArgumentNullException(nameof(a))).Account.Value));
    [On] public Task On(FriendRemoved r) => Publish(new ChatShelfChanged("friend-removed", (r ?? throw new ArgumentNullException(nameof(r))).Account.Value));
    [On] public Task On(FriendRequestReceived r) => Publish(new ChatShelfChanged("friend-request-received", (r ?? throw new ArgumentNullException(nameof(r))).RequestId));
    [On] public Task On(FriendsChanged c) => Publish(new ChatShelfChanged($"friends-{(c ?? throw new ArgumentNullException(nameof(c))).Action}", c.SubjectId));
    [On] public Task On(CallRoomStateChanged c) => Publish(new ChatShelfChanged(c?.Active == true ? "call-started" : "call-ended", c?.ConversationId));

    // ── Read-Only Queries ───────────────────────────────────────────────────

    [ReadOnlyCall, Interleaves]
    public Task<ChatShelfDto> GetShelf(bool includeArchived = false, CancellationToken ct = default) => SameBrain(() =>
        ChatWorkspaceQueryService.GetShelfAsync(Id.Brain, State.ActiveThreadId, includeArchived, Context.Time.GetUtcNow(),
            ListThreadsAsync, ListFriendsAsync, CountPendingFriendRequestsAsync, ReadUserSettingsAsync, ReadModelCatalogAsync, logger, ct));

    [ReadOnlyCall, Interleaves]
    public Task<ChatThreadPageDto> GetThread(string threadId, long sinceRevision = 0, CancellationToken ct = default) => SameBrain(() =>
        ChatWorkspaceQueryService.GetThreadAsync(Id.Brain, threadId, sinceRevision, Context.Time.GetUtcNow(),
            GetThreadEntryAsync, ReadConversationAsync, GetTypingMap, logger, ct,
            viewerAccount: ViewerAccount, listFriendsAsync: ListFriendsAsync, readProfileAsync: ReadProfileAsync, viewerPrincipal: ViewerPrincipal));

    [ReadOnlyCall, Interleaves]
    public Task<ChatPresenceMemberDto[]> GetPresence(string threadId, CancellationToken ct = default) => SameBrain(() =>
        ChatWorkspaceQueryService.GetPresenceAsync(Id.Brain, threadId, Context.Time.GetUtcNow(),
            GetThreadEntryAsync, convId => ReadConversationAsync(convId, null), GetTypingMap, logger, ct,
            viewerAccount: ViewerAccount, listFriendsAsync: ListFriendsAsync));

    // ── Commands ────────────────────────────────────────────────────────────

    public Task<ChatSendResultDto> SendMessage(string threadId, string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? clientMessageId = null, string? replyToEntryId = null, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.SendMessageAsync(Host(), threadId, text, model, attachments, clientMessageId, replyToEntryId, ct));

    public Task EditMessage(string threadId, string entryId, string text, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.EditMessageAsync(Host(), threadId, entryId, text, ct));

    public Task DeleteMessage(string threadId, string entryId, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.DeleteMessageAsync(Host(), threadId, entryId, ct));

    public Task ReactMessage(string threadId, string entryId, string emoji, bool remove = false, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.ReactMessageAsync(Host(), threadId, entryId, emoji, remove, ct));

    public Task StopRun(string threadId, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.StopRunAsync(Host(), threadId, ct));

    public Task<string> RegenerateReply(string threadId, string replyEntryId, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.RegenerateReplyAsync(Host(), threadId, replyEntryId, ct));

    public Task<ChatThreadSummaryDto> CreateInoSession(string? title = null, ModelId? model = null, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.CreateInoSessionAsync(Host(), title, model, ct));

    public Task<ChatThreadSummaryDto> CreateDm(AccountId friendAccount, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.CreateDmAsync(Host(), friendAccount, ct));

    public Task<ChatThreadSummaryDto> CreateRoom(string title, AccountId[] friendAccounts, bool includeAssistant = true, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.CreateRoomAsync(Host(), title, friendAccounts, includeAssistant, ct));

    public Task<ChatThreadSummaryDto> AddMembers(string threadId, AccountId[] accounts, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.AddMembersAsync(Host(), threadId, accounts, ct));

    public Task<ChatThreadSummaryDto> RemoveMember(string threadId, AccountId account, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.RemoveMemberAsync(Host(), threadId, account, ct));

    public Task<ChatThreadSummaryDto> OpenThread(string threadId, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.OpenThreadAsync(Host(), threadId, ct));

    public Task RenameThread(string threadId, string title, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.RenameThreadAsync(Host(), threadId, title, ct));

    public Task ArchiveThread(string threadId, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.ArchiveThreadAsync(Host(), threadId, ct));

    public Task RestoreThread(string threadId, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.RestoreThreadAsync(Host(), threadId, ct));

    public Task<int> ClearTodaySessions(CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.ClearTodaySessionsAsync(Host(), ct));

    public Task SetFavourite(string threadId, bool favourite, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.SetFavouriteAsync(Host(), threadId, favourite, ct));

    public Task SetPinned(string threadId, bool pinned, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.SetPinnedAsync(Host(), threadId, pinned, ct));

    public Task SetFolder(string threadId, string? folder, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.SetFolderAsync(Host(), threadId, folder, ct));

    public Task MarkRead(string threadId, long revision, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.MarkReadAsync(Host(), threadId, revision, ct));

    public Task LeaveThread(string threadId, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.LeaveThreadAsync(Host(), threadId, ct));

    public Task SelectModel(string threadId, ModelId model, bool makeDefault = false, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.SelectModelAsync(Host(), threadId, model, makeDefault, ct));

    [Interleaves]
    public Task SetTyping(string threadId, bool isTyping, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.SetTypingAsync(Host(), threadId, isTyping, ct));

    [Interleaves]
    public Task HeartbeatPresence(string threadId, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.HeartbeatPresenceAsync(Host(), threadId, ct));

    private T SameBrain<T>(Func<T> action)
    {
        RequireSameBrain();
        return action();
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
        Logger: logger,
        ResonanceField: () => OptionalResonanceField,
        BrainMemory: () => OptionalBrainMemory);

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

        return archived
            ? (await Directory.List(archived: true, skip: 0, take: Threads.MaxPage)).Entries
            : (await Directory.Shelf()).Entries;
    }

    private async Task<ThreadEntry?> GetThreadEntryAsync(string threadId)
        => Context.ClassOf(Threads.Type) is null ? null : await Directory.Get(threadId);

    private Task<ConversationView> ReadConversationAsync(NeuronId convId, long? sinceRevision)
        => Brain.Get<IConversation>(convId).Read(sinceRevision);

    private async Task<Friend[]> ListFriendsAsync()
    {
        if (Context.ClassOf(FriendsDefaults.TypeName) is null)
        {
            return [];
        }

        return await Friends.List();
    }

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

    private async Task<ProfileState?> ReadProfileAsync()
        => OptionalProfile is { } p ? await p.Read() : null;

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
}
