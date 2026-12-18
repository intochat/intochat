using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context.Signals;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ContractState = IntoChat.OS.Modules.Flutter.Conversations.ConversationState;

namespace IntoChat.OS.Modules.AI.Conversations;

[Neuron(IConversation.Type)]
internal sealed class ConversationNeuron(
    IServiceProvider? services = null,
    ISecretRedactor? redactor = null,
    TimeProvider? clock = null,
    ILogger<ConversationNeuron>? logger = null)
    : AiNeuron<ConversationState>, IConversation
{
    internal const int CurrentStateSchemaVersion = 1;
    private const int MaxSayCharacters = 32_000;

    internal SemaphoreSlim WriteGate { get; } = new(1, 1);
    internal Dictionary<string, DateTimeOffset> Presence { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, ConversationSupport.ReplyBuffer> Replies { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, GiTurnReceipt> PendingGiReceipts { get; } = new(StringComparer.Ordinal);
    internal ILogger Logger { get; } = (ILogger?)logger ?? NullLogger<ConversationNeuron>.Instance;
    internal IServiceProvider? Services => services;
    internal TimeProvider Clock { get; } = clock ?? services?.GetService<TimeProvider>() ?? DefaultConversationClock.Instance;
    internal ConversationId ConvId => ConversationSupport.ParseConvId(Id);
    internal ConversationSupport Sup => _sup ??= new(services, Context, Brain, Id, redactor, Clock, Logger);
    internal ConversationState StateValue => State;
    internal INeuronContext NeuronContextValue => Context;
    internal DigitalBrain.IBrain BrainValue => Brain;
    internal NeuronId NeuronIdValue => Id;

    private ConversationSupport? _sup;
    private ConversationTurnOrchestrator? _orchestrator;
    private string? _announcedLine;

    private ConversationTurnOrchestrator Orchestrator => _orchestrator ??= new(this);
    internal AccountId CallerAccountId() => Context.Caller?.For?.Account is { Length: > 0 } a ? new AccountId(a) : new AccountId(Id.Brain.Value);
    internal void RequireSameBrainAccess() => RequireSameBrain();
    internal bool IsSameBrain() => IsSameBrainCaller();
    internal Caller RequireCallerIdentity() => RequireCaller();
    internal string RequireSameBrainOwner() { RequireSameBrain(); return CallerAccountId().Value; }
    internal Task StoreStateAsync(ConversationState next) => Store(next);
    internal Task PublishSignalAsync<TSignal>(TSignal signal) where TSignal : Signal => Publish(signal);
    internal Task PublishEphemeralSignalAsync<TSignal>(TSignal signal) where TSignal : Signal => PublishEphemeral(signal);

    internal static ConversationState MigrateState(ConversationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.SchemaVersion >= CurrentStateSchemaVersion ? state : state with { SchemaVersion = CurrentStateSchemaVersion };
    }

    protected override Task OnActivate(CancellationToken cancellationToken) => Orchestrator.OnActivateAsync(cancellationToken);

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        await Orchestrator.OnDeactivateAsync();
        await base.OnDeactivate(cause, cancellationToken);
    }

    protected override Task OnReminder(string name, CancellationToken cancellationToken) => Orchestrator.OnReminderAsync(name);

    Task<ContractState> IConversation.State(CancellationToken ct) => Orchestrator.GetStateAsync(ct);

    public async Task<ConversationView> Read(long? sinceRevision = null)
    {
        await ((IConversation)this).State();
        return await Sup.BuildViewAsync(State, ConvId, Presence, Replies, sinceRevision, IsSameBrainCaller(), CallerAccountId().Value);
    }

    public Task<ConversationEntry> PostUserMessage(string text, AttachmentRef[]? attachments = null, string? clientMessageId = null, CancellationToken ct = default)
        => Orchestrator.PostUserMessageCoreAsync(text, model: null, attachments, clientMessageId, replyTo: null, ct);

    public async Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
    {
        if (State.TrustPosture != ThreadTrustPosture.CrossBrainShared && await Sup.ActiveInterruptReasonAsync(State) is { } hold)
        { throw new InvalidOperationException("Blocked: " + hold); }
        var entry = await Orchestrator.PostUserMessageCoreAsync(text, model, attachments, messageId, replyTo, CancellationToken.None);
        return State.TrustPosture == ThreadTrustPosture.CrossBrainShared ? null : EntryIds.RunOf(entry.Id);
    }

    public Task CheckWatchdogAsync(EntryId entryId, CancellationToken ct = default) => Orchestrator.CheckWatchdogAsync(entryId);
    public Task<ReplyHandle> BeginReply(string agentHandle, string? inReplyToId = null, CancellationToken ct = default) => Orchestrator.BeginReplyAsync(agentHandle, inReplyToId, ct);
    public Task<TurnSlice> BeginTurnSlice(string agentHandle, string? inReplyToId = null, CancellationToken ct = default) => Orchestrator.BeginTurnSliceAsync(agentHandle, inReplyToId, ct);
    public Task AppendCompactionCheckpoint(string agentHandle, EntryId upTo, string summaryMarkdown, CancellationToken ct = default) => Orchestrator.AppendCompactionCheckpointAsync(agentHandle, upTo, summaryMarkdown, ct);
    public Task StreamDelta(string replyId, string textDelta, CancellationToken ct = default) => Orchestrator.StreamDeltaAsync(replyId, textDelta, ct);
    public Task CompleteReply(string replyId, UiCardPayload[]? cards = null, string? singleTool = null, CancellationToken ct = default, string? modelId = null) => Orchestrator.CompleteReplyAsync(replyId, cards, singleTool, ct, modelId);
    public Task AttachGiReceipt(string replyId, GiTurnReceipt receipt, CancellationToken ct = default) => Orchestrator.AttachGiReceiptAsync(replyId, receipt, ct);
    public Task FailReply(string replyId, string error, CancellationToken ct = default) => Orchestrator.FailReplyAsync(replyId, error, ct);
    public Task RecordToolCall(string replyId, string callId, string toolName, string argumentsJson, CancellationToken ct = default) => Orchestrator.RecordToolCallAsync(replyId, callId, toolName, argumentsJson, ct);
    public Task RecordToolResult(string replyId, string callId, string toolName, string resultJson, bool ok, CancellationToken ct = default) => Orchestrator.RecordToolResultAsync(replyId, callId, toolName, resultJson, ok, ct);
    public Task<ConversationEntry> PostReply(string agentHandle, string text, UiCardPayload[]? cards = null, CancellationToken ct = default) => Orchestrator.PostReplyAsync(agentHandle, text, cards, ct);
    public Task Post(string text, string id, Visibility visibility = Visibility.Everyone, string? runId = null) => Orchestrator.PostAsync(text, id, visibility, runId);
    public Task PostCallSummary(CallSummaryDto summary, string id, CancellationToken ct = default) => Orchestrator.PostCallSummaryAsync(summary, id, ct);
    public Task Voiced(string heard, string reply, ModelId model, string id) => Orchestrator.VoicedAsync(heard, reply, model, id);
    public Task Stop() => Orchestrator.StopAsync();
    public Task<string> Regenerate(EntryId reply) => Orchestrator.RegenerateAsync(reply);

    public async Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null)
    {
        RequireSameBrain();
        ConversationSupport.ValidateKindMatchesPosture(posture, kind);
        await WriteGate.WaitAsync();
        try
        {
            if (ConversationSupport.IsPostureLocked(State) && State.TrustPosture != posture)
            { throw new InvalidOperationException($"ThreadTrustPosture is immutable after creation and cannot be changed from '{State.TrustPosture}' to '{posture}'."); }
            await CommitStateAsync(State with { TrustPosture = posture, Kind = kind, PostureLocked = true, Title = string.IsNullOrWhiteSpace(title) ? State.Title : title.Trim(), LeadAgentId = string.IsNullOrWhiteSpace(leadAgentId) ? State.LeadAgentId : leadAgentId.Trim() }, announce: false);
        }
        finally { WriteGate.Release(); }
    }

    public async Task Rename(string title, CancellationToken ct = default)
    {
        RequireSameBrain(); var validTitle = Threads.ValidTitle(title);
        await WriteGate.WaitAsync(ct);
        try { await CommitStateAsync(State with { Title = validTitle }, announce: true); }
        finally { WriteGate.Release(); }
    }

    public async Task Archive(bool archived = true, CancellationToken ct = default)
    { RequireSameBrain(); await WriteGate.WaitAsync(ct); try { await CommitStateAsync(State with { Archived = archived }, announce: true); } finally { WriteGate.Release(); } }

    public async Task Seat(string agentId, AgentDefinition definition)
    {
        RequireSameBrain(); string[] contextsToWire = [];
        await WriteGate.WaitAsync();
        try
        {
            if (ConversationSupport.PrepareSeat(State, agentId, definition, RequireCaller().HumanPresent) is { } next)
            { await CommitStateAsync(next, announce: true); contextsToWire = next.Agents.SelectMany(static a => a.Definition.Contexts).Distinct(StringComparer.Ordinal).ToArray(); }
        }
        finally { WriteGate.Release(); }
        if (Context.ClassOf("agent-context") is not null)
        { foreach (var key in contextsToWire) { await Context.Wires.Ensure<ContextUpdated>(ConversationSupport.NormalizeContextNeuronId(Id.Brain, key)); } }
    }

    [On]
    public async Task On(ContextUpdated updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        if (!updated.Ignored && State.ActiveRun is not null && await Sup.ActiveInterruptReasonAsync(State) is not null) { await Stop(); }
    }

    public Task<AgentDefinition?> ReadSeatedAgent(string agentId, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(agentId)) { return Task.FromResult<AgentDefinition?>(null); }
        var token = agentId.Trim().TrimStart('@');
        var match = State.Agents.FirstOrDefault(a => string.Equals(a.AgentId, token, StringComparison.OrdinalIgnoreCase) || string.Equals(a.Definition.Handle?.TrimStart('@'), token, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(match?.Definition);
    }

    public async Task Invite(AccountId friend, BrainId? friendBrain = null, Role role = Role.Editor)
    {
        RequireSameBrain();
        BrainId targetBrain; string? title; ThreadKind kind;
        await WriteGate.WaitAsync();
        try
        {
            var (next, invitedBrain) = await Sup.InviteAsync(State, friend, friendBrain, role);
            await CommitStateAsync(next, announce: false);
            targetBrain = invitedBrain; title = State.Title; kind = State.Kind;
        }
        finally { WriteGate.Release(); }
        if (kind == ThreadKind.DirectPerson && targetBrain != Id.Brain) { title = await Sup.ResolveHostDisplayNameAsync() ?? title; }
        await Sup.DirectoryOf(targetBrain).Invited(Id, title, kind);
    }

    public async Task RemoveMember(AccountId account)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Value);
        var removedBrain = State.Members.FirstOrDefault(member => string.Equals(member.Account, account.Value, StringComparison.Ordinal))?.Brain;
        await WriteGate.WaitAsync();
        try { if (await Sup.RevokeMemberAsync(State, account.Value) is { } next) { await CommitStateAsync(next, announce: true); } }
        finally { WriteGate.Release(); }
        if (removedBrain is { } brain && brain != Id.Brain) { await Sup.DirectoryOf(brain).Removed(Id); }
        await Sup.NudgeDirectoriesAsync(State);
    }

    public async Task Pin(string screenType, string screenKey = "default")
    {
        RequireSameBrain();
        var changed = false;
        await WriteGate.WaitAsync();
        try { if (await Sup.PinAsync(State, screenType, screenKey) is { } next) { await CommitStateAsync(next, announce: true); changed = true; } }
        finally { WriteGate.Release(); }
        if (changed) { await Sup.NudgeDirectoriesAsync(State); }
    }

    public async Task<PublishedView> Act(string screenType, string screenKey, Command command)
    {
        var view = await Sup.ActAsync(State, screenType, screenKey, command);
        await WriteGate.WaitAsync();
        try { await CommitStateAsync(State, announce: true); }
        finally { WriteGate.Release(); }
        await Sup.NudgeDirectoriesAsync(State);
        return view;
    }

    public async Task Here() => Presence[await Sup.RequireSeat(State, requireEditor: false)] = Clock.GetUtcNow();

    public async Task SetTyping(bool isTyping, CancellationToken ct = default)
    {
        var account = await Sup.RequireSeat(State, requireEditor: false);
        Presence[account] = Clock.GetUtcNow();
        await PublishEphemeral(new ConversationTyping(ConvId, account, isTyping));
    }

    public async Task Leave()
    {
        var account = await Sup.RequireSeat(State, requireEditor: false);
        Presence.Remove(account);
        if (IsSameBrainCaller()) { return; }
        await WriteGate.WaitAsync();
        try { if (await Sup.RevokeMemberAsync(State, account) is { } next) { await CommitStateAsync(next, announce: true); } }
        finally { WriteGate.Release(); }
        await Sup.NudgeDirectoriesAsync(State);
    }

    public async Task React(EntryId target, string emoji, bool remove = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji); var clean = emoji.Trim();
        if (clean.Length > ConversationEdits.MaxEmojiCharacters) { throw new ArgumentException($"Reaction emoji cannot exceed {ConversationEdits.MaxEmojiCharacters} characters.", nameof(emoji)); }
        await Orchestrator.CommitEntryMutationAsync(target, (said, account) => ConversationEdits.ApplyReactionToSaid(said, clean, account, remove));
    }

    public async Task Edit(EntryId target, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text); var trimmed = text.Trim();
        if (trimmed.Length > MaxSayCharacters) { throw new ArgumentOutOfRangeException(nameof(text), $"Message exceeds the {MaxSayCharacters}-character limit."); }
        var masked = await Sup.Mask(trimmed);
        await Orchestrator.CommitEntryMutationAsync(target, (said, account) => ConversationEdits.ApplyEditToSaid(said, masked, account, Clock.GetUtcNow()));
    }

    public Task Delete(EntryId target) => Orchestrator.CommitEntryMutationAsync(target, (said, account) => ConversationEdits.ApplyDeleteToSaid(said, account, IsSameBrainCaller(), Clock.GetUtcNow()));

    public async Task NotifyCallActivity(string roomId, bool active, bool videoEnabled = false, string? hostBrain = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        if (!IsSameBrainCaller()) { await Sup.RequireSeat(State, requireEditor: false); }
        await Sup.NotifyCallActivityAsync(State, IsSameBrainCaller() ? Id.Brain : RequireCaller().Brain, roomId.Trim(), active, videoEnabled, hostBrain);
    }

    [On]
    public async Task On(FriendRemoved removed)
    {
        ArgumentNullException.ThrowIfNull(removed); Presence.Remove(removed.Account.Value);
        await WriteGate.WaitAsync();
        try { if (await Sup.RevokeMemberAsync(State, removed.Account.Value) is { } next) { await CommitStateAsync(next, announce: false); } }
        finally { WriteGate.Release(); }
    }

    internal async Task CommitStateAsync(ConversationState next, bool announce, string? activityText = null)
    {
        using var _ = Sup.OwnModuleIfForeign();
        var committed = next with { SchemaVersion = next.SchemaVersion < CurrentStateSchemaVersion ? CurrentStateSchemaVersion : next.SchemaVersion, Revision = announce ? State.Revision + 1 : State.Revision };
        committed = await ConversationCasPageStore.SealOverflowIfNeededAsync(committed, Id.Brain, Sup.CasStore);
        await Store(committed);
        if (!announce) { return; }
        string? latest = committed.ActiveRun is null && ConversationSupport.LatestPreview(committed) is var line && !string.Equals(line, _announcedLine ?? "", StringComparison.Ordinal) ? (_announcedLine = line) : null;
        try { await Publish(new ConversationChanged(ConvId, committed.Revision) { ActivityText = activityText is null ? null : ConversationSupport.ClipActivity(activityText), LatestLine = latest }); }
        catch (Exception error) { Logger.LogWarning(error, "ConversationChanged signal delivery failed."); }
    }
}
