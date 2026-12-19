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
using IntoChat.OS.Modules.Apps;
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

    internal SemaphoreSlim WriteGate { get; } = new(1, 1);
    internal Dictionary<string, DateTimeOffset> Presence { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, ConversationReplyBuffer> Replies { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, GiTurnReceipt> PendingGiReceipts { get; } = new(StringComparer.Ordinal);
    internal ILogger Logger { get; } = (ILogger?)logger ?? NullLogger<ConversationNeuron>.Instance;
    internal IServiceProvider? Services => services;
    internal TimeProvider Clock { get; } = clock ?? services?.GetService<TimeProvider>() ?? DefaultConversationClock.Instance;
    internal ConversationId ConvId => ConversationSupport.ParseConvId(Id);
    internal ConversationSupport Sup => _sup ??= new(services, Context, Brain, Id, redactor, Clock, Logger);
    internal ConversationState StateValue => State;
    internal INeuronContext NeuronContextValue => Context;
    internal IBrain BrainValue => Brain;
    internal NeuronId NeuronIdValue => Id;

    private ConversationSupport? _sup;
    private ConversationResponderService? _responder;
    private ConversationTurnService? _turnService;
    private ConversationMembershipHandler? _membership;
    private string? _announcedLine;

    private ConversationResponderService Responder => _responder ??= new(this);
    private ConversationTurnService TurnService => _turnService ??= new(this, Responder);
    private ConversationMembershipHandler Membership => _membership ??= new(this, TurnService);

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

    protected override Task OnActivate(CancellationToken cancellationToken) => TurnService.OnActivateAsync(cancellationToken);

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        await TurnService.OnDeactivateAsync();
        await base.OnDeactivate(cause, cancellationToken);
    }

    protected override Task OnReminder(string name, CancellationToken cancellationToken) => Responder.OnReminderAsync(name);
    Task<ContractState> IConversation.State(CancellationToken ct) => TurnService.GetStateAsync(ct);

    public async Task<ConversationView> Read(long? sinceRevision = null)
    {
        await ((IConversation)this).State();
        return await Sup.BuildViewAsync(State, ConvId, Presence, Replies, sinceRevision, IsSameBrainCaller(), CallerAccountId().Value);
    }

    public Task<ConversationEntry> PostUserMessage(string text, AttachmentRef[]? attachments = null, string? clientMessageId = null, CancellationToken ct = default)
        => TurnService.PostUserMessageCoreAsync(text, model: null, attachments, clientMessageId, replyTo: null, ct);

    public async Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
    {
        if (State.TrustPosture != ThreadTrustPosture.CrossBrainShared && await Sup.ActiveInterruptReasonAsync(State) is { } hold)
        {
            throw new InvalidOperationException("Blocked: " + hold);
        }

        var entry = await TurnService.PostUserMessageCoreAsync(text, model, attachments, messageId, replyTo, CancellationToken.None);
        return State.TrustPosture == ThreadTrustPosture.CrossBrainShared ? null : EntryIds.RunOf(entry.Id);
    }

    public Task CheckWatchdogAsync(EntryId entryId, CancellationToken ct = default) => Responder.CheckWatchdogAsync(entryId);
    public Task<ReplyHandle> BeginReply(string agentHandle, string? inReplyToId = null, CancellationToken ct = default) => TurnService.BeginReplyAsync(agentHandle, inReplyToId, ct);
    public Task<TurnSlice> BeginTurnSlice(string agentHandle, string? inReplyToId = null, CancellationToken ct = default) => TurnService.BeginTurnSliceAsync(agentHandle, inReplyToId, ct);
    public Task AppendCompactionCheckpoint(string agentHandle, EntryId upTo, string summaryMarkdown, CancellationToken ct = default) => TurnService.AppendCompactionCheckpointAsync(agentHandle, upTo, summaryMarkdown, ct);
    public Task StreamDelta(string replyId, string textDelta, CancellationToken ct = default) => TurnService.StreamDeltaAsync(replyId, textDelta, ct);
    public Task CompleteReply(string replyId, UiCardPayload[]? cards = null, string? singleTool = null, CancellationToken ct = default, string? modelId = null) => TurnService.CompleteReplyAsync(replyId, cards, singleTool, ct, modelId);
    public Task AttachGiReceipt(string replyId, GiTurnReceipt receipt, CancellationToken ct = default) => TurnService.AttachGiReceiptAsync(replyId, receipt, ct);
    public Task FailReply(string replyId, string error, CancellationToken ct = default) => TurnService.FailReplyAsync(replyId, error, ct);
    public Task RecordToolCall(string replyId, string callId, string toolName, string argumentsJson, CancellationToken ct = default) => TurnService.RecordToolCallAsync(replyId, callId, toolName, argumentsJson, ct);
    public Task RecordToolResult(string replyId, string callId, string toolName, string resultJson, bool ok, CancellationToken ct = default) => TurnService.RecordToolResultAsync(replyId, callId, toolName, resultJson, ok, ct);
    public Task<ConversationEntry> PostReply(string agentHandle, string text, UiCardPayload[]? cards = null, CancellationToken ct = default) => TurnService.PostReplyAsync(agentHandle, text, cards, ct);
    public Task Post(string text, string id, Visibility visibility = Visibility.Everyone, string? runId = null) => TurnService.PostAsync(text, id, visibility, runId);
    public Task PostCallSummary(CallSummaryDto summary, string id, CancellationToken ct = default) => TurnService.PostCallSummaryAsync(summary, id, ct);
    public Task Voiced(string heard, string reply, ModelId model, string id) => TurnService.VoicedAsync(heard, reply, model, id);
    public Task Stop() => TurnService.StopAsync();
    public Task<string> Regenerate(EntryId reply) => TurnService.RegenerateAsync(reply);

    public Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null) => Membership.ConfigureAsync(posture, kind, title, leadAgentId);

    public async Task Rename(string title, CancellationToken ct = default)
    {
        RequireSameBrain();
        var validTitle = Threads.ValidTitle(title);
        await WriteGate.WaitAsync(ct);
        try { await CommitStateAsync(State with { Title = validTitle }, announce: true); }
        finally { WriteGate.Release(); }
    }

    public async Task Archive(bool archived = true, CancellationToken ct = default)
    {
        RequireSameBrain();
        await WriteGate.WaitAsync(ct);
        try { await CommitStateAsync(State with { Archived = archived }, announce: true); }
        finally { WriteGate.Release(); }
    }

    public Task Seat(string agentId, AgentDefinition definition) => Membership.SeatAsync(agentId, definition);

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

    public Task Invite(AccountId friend, BrainId? friendBrain = null, Role role = Role.Editor) => Membership.InviteAsync(friend, friendBrain, role);
    public Task RemoveMember(AccountId account) => Membership.RemoveMemberAsync(account);
    public Task Pin(string screenType, string screenKey = "default") => Membership.PinAsync(screenType, screenKey);
    public Task<PublishedView> Act(string screenType, string screenKey, Command command) => Membership.ActAsync(screenType, screenKey, command);
    public async Task Here() => Presence[await Sup.Room.RequireSeat(State, requireEditor: false)] = Clock.GetUtcNow();

    public async Task SetTyping(bool isTyping, CancellationToken ct = default)
    {
        var account = await Sup.Room.RequireSeat(State, requireEditor: false);
        Presence[account] = Clock.GetUtcNow();
        await PublishEphemeral(new ConversationTyping(ConvId, account, isTyping));
    }

    public Task Leave() => Membership.LeaveAsync();
    public Task React(EntryId target, string emoji, bool remove = false) => Membership.ReactAsync(target, emoji, remove);
    public Task Edit(EntryId target, string text) => Membership.EditAsync(target, text);
    public Task Delete(EntryId target)
        => TurnService.CommitEntryMutationAsync(target, (said, account) => ConversationEdits.ApplyDeleteToSaid(said, account, IsSameBrainCaller(), Clock.GetUtcNow()));

    public async Task NotifyCallActivity(string roomId, bool active, bool videoEnabled = false, string? hostBrain = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        if (!IsSameBrainCaller()) { await Sup.Room.RequireSeat(State, requireEditor: false); }
        await Sup.Room.NotifyCallActivityAsync(State, IsSameBrainCaller() ? Id.Brain : RequireCaller().Brain, roomId.Trim(), active, videoEnabled, hostBrain);
    }

    [On]
    public async Task On(FriendRemoved removed)
    {
        ArgumentNullException.ThrowIfNull(removed);
        Presence.Remove(removed.Account.Value);
        await WriteGate.WaitAsync();
        try { if (await Sup.Room.RevokeMemberAsync(State, removed.Account.Value) is { } next) { await CommitStateAsync(next, announce: false); } }
        finally { WriteGate.Release(); }
    }

    internal async Task CommitStateAsync(ConversationState next, bool announce, string? activityText = null)
    {
        using var _ = Sup.OwnModuleIfForeign();
        var committed = next with { SchemaVersion = next.SchemaVersion < CurrentStateSchemaVersion ? CurrentStateSchemaVersion : next.SchemaVersion, Revision = announce ? State.Revision + 1 : State.Revision };
        committed = await ConversationCasPageStore.SealOverflowIfNeededAsync(committed, Id.Brain, Sup.CasStore);
        await Store(committed);
        if (!announce) { return; }
        var latest = committed.ActiveRun is null && ConversationSupport.LatestPreview(committed) is var line && !string.Equals(line, _announcedLine ?? "", StringComparison.Ordinal) ? (_announcedLine = line) : null;
        try { await Publish(new ConversationChanged(ConvId, committed.Revision) { ActivityText = activityText is null ? null : ConversationSupport.ClipActivity(activityText), LatestLine = latest }); }
        catch (Exception error) { Logger.LogWarning(error, "ConversationChanged signal delivery failed."); }
    }
}
