using IntoChat.Chat;
using IntoChat.Invocation;
using IntoChat.Modules.AI.Calls;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Operations;
using IntoChat.State;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

[GenerateSerializer, Alias("chat.shelf-state")]
[ExportableState]
internal sealed record ChatShelfState
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public string ActiveThreadId { get; init; } = ChatWorkspaceDomain.MainThreadId;
    [Id(2)] public ThreadEntry[] Entries { get; init; } = [];
}

[Neuron(ChatDefaults.ShelfNeuronType, State = "chat-shelf")]
internal sealed partial class ChatShelfNeuron(
    ILogger<ChatShelfNeuron> logger,
    IServiceProvider? services = null)
    : Neuron<ChatShelfState>
{
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _typing = new(StringComparer.Ordinal);

    static ChatShelfNeuron()
    {
        RuntimeProtocol.Register(ChatJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle { get; } = new(
        Name: ChatDefaults.AppName,
        Version: "5.0.0",
        Manifest: new SoftwareScreenSpec("Chat", "Chat with @Ino, friends, DMs, encrypted rooms, and voice/video calls.",
            [], [], [], Icon: "message-square", Category: "Social", Dock: 1),
        Spec: string.Empty,
        Files: new Dictionary<string, string>(StringComparer.Ordinal),
        CompiledType: typeof(ChatShelfNeuron).AssemblyQualifiedName);

    internal ILogger Logger => logger;
    internal IServiceProvider? Services => services;
    internal BrainId OwnBrain => Id.Brain;
    internal ChatShelfState CurrentState => State;
    internal ThreadDirectoryRelayAuth RelayAuth => new(Id.Brain, IsSameBrainCaller, () => Context.Caller, services, FaultedAsync, logger);
    internal IFriends Friends => Brain.Get<IFriends>(FriendsDefaults.Id(Id.Brain.Value));
    internal IUserSettings? OptionalUserSettings => Context.ClassOf("os.settings") is not null ? Brain.Get<IUserSettings>(new NeuronId(Id.Brain, "os.settings", "settings")) : null;
    internal IProfile? OptionalProfile => Context.ClassOf("os.profile") is not null ? Brain.Get<IProfile>(new NeuronId(Id.Brain, "os.profile", "profile")) : null;
    internal IModelCatalog? OptionalModelCatalog => Context.ClassOf("ai.models") is not null ? Brain.Get<IModelCatalog>(new NeuronId(Id.Brain, "ai.models", "main")) : null;
    internal IResonanceField? OptionalResonanceField => Context.ClassOf("ai.resonance") is not null ? Brain.Get<IResonanceField>(new NeuronId(Id.Brain, "ai.resonance", IResonanceField.DefaultKey)) : null;
    internal IBrainMemory? OptionalBrainMemory => Context.ClassOf(IBrainMemory.NeuronType) is not null ? Brain.Get<IBrainMemory>(new NeuronId(Id.Brain, IBrainMemory.NeuronType, IBrainMemory.DefaultKey)) : null;
    internal string ViewerAccount => Context.Caller?.For?.Account is { Length: > 0 } a ? a : (Context.Caller?.For?.Principal is { Length: > 0 } p ? p : Id.Brain.Value);
    internal string? ViewerPrincipal => Context.Caller?.For?.Principal is { Length: > 0 } p ? p : null;

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        if (services?.GetService(typeof(DigitalBrain.Runtime.Orleans.Hosting.OrleansBrainFactory)) is not null)
        {
            ScheduleDeferredBrainWideWires(
                Context,
                Context.Caller,
                services?.GetService(typeof(IntoChat.Access.CallerAuthority)) as IntoChat.Access.CallerAuthority,
                Id.Brain,
                logger);
            return;
        }

        await EnsureBrainWideWiresAsync(Context);
    }

    private static void ScheduleDeferredBrainWideWires(
        IntoChat.Neurons.INeuronContext context,
        IntoChat.Access.Caller? caller,
        IntoChat.Access.CallerAuthority? edge,
        BrainId targetBrain,
        ILogger logger)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                using var _ = caller is not null ? edge?.Enter(caller) : edge?.Enter(edge.Kernel(targetBrain));
                await EnsureBrainWideWiresAsync(context);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Deferred brain-wide wire setup skipped for {Brain}.", targetBrain);
            }
        }, CancellationToken.None);
    }

    private static Task EnsureBrainWideWiresAsync(IntoChat.Neurons.INeuronContext context)
        => context.Wires.EnsureBrainWide(
            typeof(ConversationChanged),
            typeof(FriendAdded),
            typeof(FriendRemoved),
            typeof(FriendsChanged),
            typeof(CallRoomStateChanged));

    [On] public Task On(FriendAdded a) => Publish(new ChatShelfChanged("friend-added", (a ?? throw new ArgumentNullException(nameof(a))).Account.Value));
    [On] public Task On(FriendRemoved r) => Publish(new ChatShelfChanged("friend-removed", (r ?? throw new ArgumentNullException(nameof(r))).Account.Value));
    [On] public Task On(FriendsChanged c) => Publish(new ChatShelfChanged($"friends-{(c ?? throw new ArgumentNullException(nameof(c))).Action}", c.SubjectId));
    [On] public Task On(CallRoomStateChanged c) => Publish(new ChatShelfChanged(c?.Active == true ? "call-started" : "call-ended", c?.ConversationId));

    [On]
    public async Task On(ConversationChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (changed.ActivityText is null && changed.LatestLine is null) { return; }
        await TouchDirectoryEntryAsync(changed.Id.Value, changed.ActivityText, changed.LatestLine);
    }

    internal NeuronId ResolveThreadNeuronId(string? threadId, ThreadEntry? entry = null)
    {
        var clean = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var resolved = entry ?? FindEntry(clean);
        return ChatWorkspaceDomain.ResolveConversationNeuronId(Id.Brain, clean, resolved);
    }

    internal Task<TReply> AskThreadAsync<TReply>(NeuronId threadId, Signal request, CancellationToken ct = default) where TReply : Signal
        => ChatRuntimeDispatcher.AskNeuronAsync<TReply>(services, threadId, request, ct);

    internal Task SendThreadAsync(NeuronId threadId, Signal signal, CancellationToken ct = default)
        => ChatRuntimeDispatcher.DispatchAsync(services, threadId, signal, ct);

    internal ThreadEntry? FindEntry(string id)
        => Array.Find(State.Entries, e => string.Equals(e.Id, id, StringComparison.Ordinal));

    internal ThreadEntry? FindByThreadOrId(NeuronId thread, string entryId)
        => Array.Find(State.Entries, e => (e.Thread is { } t && t == thread) || string.Equals(e.Id, entryId, StringComparison.Ordinal));

    internal DateTimeOffset NextTimestamp()
    {
        var now = Context.Time.GetUtcNow();
        var latest = State.Entries.Length == 0 ? DateTimeOffset.MinValue : State.Entries.Max(static e => e.UpdatedAt);
        return now > latest ? now : latest.AddTicks(1);
    }

    internal async Task WriteShelfStateAsync(
        ThreadEntry[] entries,
        string? activeThreadId,
        NeuronId? changedThread = null,
        string? action = null,
        string? shelfAction = null,
        string? shelfThreadId = null)
    {
        var next = State with
        {
            Revision = State.Revision + 1,
            Entries = entries,
            ActiveThreadId = string.IsNullOrWhiteSpace(activeThreadId) ? State.ActiveThreadId : activeThreadId,
        };
        var signals = new List<Signal>(2)
        {
            new ThreadDirectoryChanged(Id.FullKey(), next.Revision, changedThread, action),
        };
        if (shelfAction is not null)
        {
            signals.Add(new ChatShelfChanged(shelfAction, shelfThreadId));
        }
        await Save(next, signals);
    }

    internal void RecordTyping(string threadId, string account, bool isTyping)
    {
        if (!_typing.TryGetValue(threadId, out var map))
        {
            if (!isTyping) { return; }
            map = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
            _typing[threadId] = map;
        }
        if (isTyping) { map[account] = Context.Time.GetUtcNow(); } else { map.Remove(account); }
    }

    internal IReadOnlyDictionary<string, DateTimeOffset>? GetTypingMap(string threadId)
        => _typing.TryGetValue(threadId, out var map) ? map : null;

    internal void RequireOwnerBrain() => _ = RequireSameBrain(FriendRelay.Refused);

    internal static string ValidEntryId(string id)
        => Threads.IsValidId(id) ? id : throw new ArgumentException("Thread id must be 1 to 256 non-control characters.", nameof(id));

    private async Task FaultedAsync(string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try { await Publish(new OperationFaulted(operation, "threads.read", Retryable: true, detail)); }
        catch (Exception pubErr) when (pubErr is not OperationCanceledException and not OutOfMemoryException)
        {
            logger.LogWarning(pubErr, "Publishing {Operation} fault failed.", operation);
        }
    }
}
