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
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

[GenerateSerializer, Alias("chat.workspace-state")]
internal sealed record ChatWorkspaceState
{
    [Id(0)] public string ActiveThreadId { get; init; } = ChatWorkspaceDomain.MainThreadId;
}

[Neuron(ChatWorkspaceDefaults.TypeName, State = "chat-workspace")]
[OwnerSurface]
internal sealed partial class ChatWorkspaceNeuron(ILogger<ChatWorkspaceNeuron> logger, IServiceProvider? services = null)
    : Neuron<ChatWorkspaceState>, IChatWorkspace
{
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _typing = new(StringComparer.Ordinal);
    private int _defaultBehaviorsMountState;

    static ChatWorkspaceNeuron() { RuntimeProtocol.Register(ChatWorkspaceJsonContext.Default); }

    public static AppBundle Bundle { get; } = new(
        Name: ChatWorkspaceDefaults.AppName, Version: "4.0.0",
        Manifest: new AppManifest("Chat", "Chat with @Ino, friends, DMs, encrypted rooms, and voice/video calls.",
            [], [], [], Icon: "message-square", Category: "Social", Dock: 1),
        Spec: string.Empty, Files: new Dictionary<string, string>(StringComparer.Ordinal),
        CompiledType: typeof(ChatWorkspaceNeuron).AssemblyQualifiedName);

    private IThreadDirectory Directory => Brain.Get<IThreadDirectory>(new NeuronId(Id.Brain, Threads.Type, IThreadDirectory.DefaultKey));
    private IFriends Friends => Brain.Get<IFriends>(FriendsDefaults.Id(Id.Brain.Value));
    private IUserSettings? OptionalUserSettings => Context.ClassOf("os.settings") is not null ? Brain.Get<IUserSettings>(new NeuronId(Id.Brain, "os.settings", "settings")) : null;
    private IProfile? OptionalProfile => Context.ClassOf("os.profile") is not null ? Brain.Get<IProfile>(new NeuronId(Id.Brain, "os.profile", "profile")) : null;
    private string ViewerAccount => Context.Caller?.For?.Account is { Length: > 0 } a ? a : (Context.Caller?.For?.Principal is { Length: > 0 } p ? p : Id.Brain.Value);
    private string? ViewerPrincipal => Context.Caller?.For?.Principal is { Length: > 0 } p ? p : null;
    private IModelCatalog? OptionalModelCatalog => Context.ClassOf("ai.models") is not null ? Brain.Get<IModelCatalog>(new NeuronId(Id.Brain, "ai.models", "main")) : null;
    private IResonanceField? OptionalResonanceField => Context.ClassOf("ai.resonance") is not null ? Brain.Get<IResonanceField>(new NeuronId(Id.Brain, "ai.resonance", IResonanceField.DefaultKey)) : null;
    private IBrainMemory? OptionalBrainMemory => Context.ClassOf(IBrainMemory.NeuronType) is not null ? Brain.Get<IBrainMemory>(new NeuronId(Id.Brain, IBrainMemory.NeuronType, IBrainMemory.DefaultKey)) : null;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await Context.Wires.EnsureBrainWide(
            typeof(ThreadDirectoryChanged), typeof(ThreadRevisionChanged),
            typeof(FriendAdded), typeof(FriendRemoved), typeof(FriendRequestReceived),
            typeof(FriendsChanged), typeof(CallRoomStateChanged));
        ScheduleDefaultBehaviorsMountIfNeeded();
    }

    [On] public Task On(ThreadDirectoryChanged c) => Publish(new ChatShelfChanged(c?.Action ?? "directory-changed", c?.Thread is { } t ? Threads.EntryIdFor(Id.Brain, t) : null));
    [On] public Task On(ThreadRevisionChanged c) => Publish(new ChatShelfChanged("thread-revision-changed", c is null ? null : Threads.EntryIdFor(Id.Brain, c.Thread)));
    [On] public Task On(FriendAdded a) => Publish(new ChatShelfChanged("friend-added", (a ?? throw new ArgumentNullException(nameof(a))).Account.Value));
    [On] public Task On(FriendRemoved r) => Publish(new ChatShelfChanged("friend-removed", (r ?? throw new ArgumentNullException(nameof(r))).Account.Value));
    [On] public Task On(FriendRequestReceived r) => Publish(new ChatShelfChanged("friend-request-received", (r ?? throw new ArgumentNullException(nameof(r))).RequestId));
    [On] public Task On(FriendsChanged c) => Publish(new ChatShelfChanged($"friends-{(c ?? throw new ArgumentNullException(nameof(c))).Action}", c.SubjectId));
    [On] public Task On(CallRoomStateChanged c) => Publish(new ChatShelfChanged(c?.Active == true ? "call-started" : "call-ended", c?.ConversationId));

    [ReadOnlyCall, Interleaves]
    public Task<ChatShelfDto> GetShelf(bool includeArchived = false, CancellationToken ct = default) => SameBrain(() =>
        ChatWorkspaceQueryService.GetShelfAsync(Id.Brain, State.ActiveThreadId, includeArchived, Context.Time.GetUtcNow(),
            ListThreadsAsync, ListFriendsAsync, CountPendingFriendRequestsAsync, ReadUserSettingsAsync, ReadModelCatalogAsync, logger, ct));

    [ReadOnlyCall, Interleaves]
    public Task<ChatThreadPageDto> GetThread(string threadId, long sinceRevision = 0, CancellationToken ct = default) => SameBrain(() =>
        ChatWorkspaceQueryService.GetThreadAsync(Id.Brain, threadId, sinceRevision, Context.Time.GetUtcNow(),
            GetThreadEntryAsync, ReadConversationAsync, GetTypingMap, logger, ct, ViewerAccount, ListFriendsAsync, ReadProfileAsync, ViewerPrincipal));

    [ReadOnlyCall, Interleaves]
    public Task<ChatPresenceMemberDto[]> GetPresence(string threadId, CancellationToken ct = default) => SameBrain(() =>
        ChatWorkspaceQueryService.GetPresenceAsync(Id.Brain, threadId, Context.Time.GetUtcNow(),
            GetThreadEntryAsync, convId => ReadConversationAsync(convId, null), GetTypingMap, logger, ct, ViewerAccount, ListFriendsAsync));

    public Task<ChatSendResultDto> SendMessage(string threadId, string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? clientMessageId = null, string? replyToEntryId = null, CancellationToken ct = default)
        => SameBrain(() => ChatWorkspaceCommandService.SendMessageAsync(Host(), threadId, text, model, attachments, clientMessageId, replyToEntryId, ct));
    public Task EditMessage(string threadId, string entryId, string text, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.EditMessageAsync(Host(), threadId, entryId, text, ct));
    public Task DeleteMessage(string threadId, string entryId, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.DeleteMessageAsync(Host(), threadId, entryId, ct));
    public Task ReactMessage(string threadId, string entryId, string emoji, bool remove = false, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.ReactMessageAsync(Host(), threadId, entryId, emoji, remove, ct));
    public Task StopRun(string threadId, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.StopRunAsync(Host(), threadId, ct));
    public Task<string> RegenerateReply(string threadId, string replyEntryId, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.RegenerateReplyAsync(Host(), threadId, replyEntryId, ct));
    public Task<ChatThreadSummaryDto> CreateInoSession(string? title = null, ModelId? model = null, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.CreateInoSessionAsync(Host(), title, model, ct));
    public Task<ChatThreadSummaryDto> CreateDm(AccountId friendAccount, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.CreateDmAsync(Host(), friendAccount, ct));
    public Task<ChatThreadSummaryDto> CreateRoom(string title, AccountId[] friendAccounts, bool includeAssistant = true, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.CreateRoomAsync(Host(), title, friendAccounts, includeAssistant, ct));
    public Task<ChatThreadSummaryDto> AddMembers(string threadId, AccountId[] accounts, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.AddMembersAsync(Host(), threadId, accounts, ct));
    public Task<ChatThreadSummaryDto> RemoveMember(string threadId, AccountId account, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.RemoveMemberAsync(Host(), threadId, account, ct));
    public Task<ChatThreadSummaryDto> OpenThread(string threadId, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.OpenThreadAsync(Host(), threadId, ct));
    public Task RenameThread(string threadId, string title, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.RenameThreadAsync(Host(), threadId, title, ct));
    public Task ArchiveThread(string threadId, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.ArchiveThreadAsync(Host(), threadId, ct));
    public Task RestoreThread(string threadId, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.RestoreThreadAsync(Host(), threadId, ct));
    public Task<int> ClearTodaySessions(CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.ClearTodaySessionsAsync(Host(), ct));
    public Task SetFavourite(string threadId, bool favourite, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.SetFavouriteAsync(Host(), threadId, favourite, ct));
    public Task SetPinned(string threadId, bool pinned, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.SetPinnedAsync(Host(), threadId, pinned, ct));
    public Task SetFolder(string threadId, string? folder, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.SetFolderAsync(Host(), threadId, folder, ct));
    public Task MarkRead(string threadId, long revision, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.MarkReadAsync(Host(), threadId, revision, ct));
    public Task LeaveThread(string threadId, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.LeaveThreadAsync(Host(), threadId, ct));
    public Task SelectModel(string threadId, ModelId model, bool makeDefault = false, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.SelectModelAsync(Host(), threadId, model, makeDefault, ct));
    [Interleaves] public Task SetTyping(string threadId, bool isTyping, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.SetTypingAsync(Host(), threadId, isTyping, ct));
    [Interleaves] public Task HeartbeatPresence(string threadId, CancellationToken ct = default) => SameBrain(() => ChatWorkspaceCommandService.HeartbeatPresenceAsync(Host(), threadId, ct));

    private void ScheduleDefaultBehaviorsMountIfNeeded()
    {
        if (Volatile.Read(ref _defaultBehaviorsMountState) != 0 || Context.ClassOf("behavior.host") is null || services?.GetService<IDefaultBehaviorSeeder>() is not { } seeder) { return; }
        if (Context.Caller is { } caller && GuestSurface.Is(caller)) { return; }
        if (Interlocked.CompareExchange(ref _defaultBehaviorsMountState, 1, 0) != 0) { return; }

        var brainId = Id.Brain;
        var capturedPerson = Context.Caller is { Actor: Actor.Person } pc ? pc : null;
        var ownerFor = Context.Caller?.For;
        var proxies = services.GetService<INeuronProxies>();
        var authority = services.GetService<EdgeAuthority>();
        var hasSkills = Context.ClassOf("workspace.skill") is not null;
        if (proxies is null || authority is null) { Interlocked.Exchange(ref _defaultBehaviorsMountState, 0); return; }

        _ = Task.Run(async () =>
        {
            try
            {
                var seedCaller = capturedPerson
                    ?? (ownerFor is { } person && !DigitalBrain.Capabilities.AppPrincipal.IsApp(person.Principal)
                        ? authority.Person(person.Principal, person.Account, brainId)
                        : authority.Kernel(brainId));
                using var callerScope = authority.Enter(seedCaller);
                var host = proxies.Get<IBehaviorHost>(new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey));
                Func<string, Modules.Behaviors.ISkill?>? skillResolver = hasSkills
                    ? skillId => proxies.Get<Modules.Behaviors.ISkill>(new NeuronId(brainId, "workspace.skill", IScriptCursor.Name(skillId)))
                    : null;
                await seeder.EnsureMountedAsync(host, CancellationToken.None, skillResolver);
                Interlocked.Exchange(ref _defaultBehaviorsMountState, 2);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Interlocked.Exchange(ref _defaultBehaviorsMountState, 0);
                LogDefaultBehaviorSkipped(logger, error);
            }
        });
    }

    private T SameBrain<T>(Func<T> action) { RequireSameBrain(); return action(); }

    private ChatWorkspaceCommandHost Host() => new(
        Id.Brain, Context.Caller?.For?.Account is { Length: > 0 } a ? a : Id.Brain.Value, Context.Time.GetUtcNow,
        () => Directory, () => Friends, () => OptionalUserSettings, Brain.Get<IConversation>, SetActiveThreadAsync,
        EmitShelfChangedAsync, RecordTyping, logger, () => OptionalResonanceField, () => OptionalBrainMemory);

    private async Task SetActiveThreadAsync(string threadId)
    {
        if (!string.Equals(State.ActiveThreadId, threadId, StringComparison.Ordinal)) { await Store(State with { ActiveThreadId = threadId }); }
    }

    private Task EmitShelfChangedAsync(string action, string? threadId) => Publish(new ChatShelfChanged(action, threadId));

    private void RecordTyping(string threadId, string account, bool isTyping)
    {
        if (!_typing.TryGetValue(threadId, out var map))
        {
            if (!isTyping) { return; }
            map = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
            _typing[threadId] = map;
        }
        if (isTyping) { map[account] = Context.Time.GetUtcNow(); } else { map.Remove(account); }
    }

    private IReadOnlyDictionary<string, DateTimeOffset>? GetTypingMap(string threadId) => _typing.TryGetValue(threadId, out var map) ? map : null;
    private async Task<ThreadEntry[]> ListThreadsAsync(bool archived)
        => Context.ClassOf(Threads.Type) is null ? [] : (archived ? (await Directory.List(true, 0, Threads.MaxPage)).Entries : (await Directory.Shelf()).Entries);
    private async Task<ThreadEntry?> GetThreadEntryAsync(string threadId) => Context.ClassOf(Threads.Type) is null ? null : await Directory.Get(threadId);
    private Task<ConversationView> ReadConversationAsync(NeuronId convId, long? sinceRevision) => Brain.Get<IConversation>(convId).Read(sinceRevision);
    private async Task<Friend[]> ListFriendsAsync() => Context.ClassOf(FriendsDefaults.TypeName) is null ? [] : await Friends.List();
    private async Task<int> CountPendingFriendRequestsAsync()
        => Context.ClassOf(FriendsDefaults.TypeName) is null ? 0 : (await Friends.IncomingRequests()).Count(static r => r.Status == FriendRequestStatus.Pending);
    private async Task<UserSettingsState?> ReadUserSettingsAsync() => OptionalUserSettings is { } s ? await s.Read() : null;
    private async Task<ProfileState?> ReadProfileAsync() => OptionalProfile is { } p ? await p.Read() : null;

    private async Task<(ModelCard[] Cards, ModelAvailability[] Availability)> ReadModelCatalogAsync()
    {
        if (OptionalModelCatalog is not { } catalog) { return ([], []); }
        var cardsTask = catalog.List();
        var availabilityTask = catalog.Availability();
        await Task.WhenAll(cardsTask, availabilityTask);
        return (await cardsTask, await availabilityTask);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Default Ino C# behavior mounting skipped during ChatWorkspaceNeuron activation.")]
    private static partial void LogDefaultBehaviorSkipped(ILogger logger, Exception error);
}
