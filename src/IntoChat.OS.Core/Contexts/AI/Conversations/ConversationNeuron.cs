using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Context.Signals;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.AI.Memory;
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
    private const int MaxSayCharacters = 32_000;
    private const int MaxTrackedStartedReplies = 256;
    private const string WatchdogTimerName = "conversation.watchdog";
    private const string ResponderTimeoutTimerName = "conversation.responder.timeout";
    private static readonly TimeSpan WatchdogDelay = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _presence = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConversationSupport.ReplyBuffer> _replies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GiTurnReceipt> _pendingGiReceipts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _startedReplies = new(StringComparer.Ordinal);
    private readonly Queue<string> _startedRepliesOrder = new();
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<ConversationNeuron>.Instance;
    private PendingWatchdog? _pendingWatchdog;
    private ParkedResponder? _parkedResponder;
    private ConversationSupport? _sup;
    private string? _announcedLine;

    private sealed record PendingWatchdog(EntryId EntryId, string? RunId, string Text, string? ModelId, string Author);
    private sealed record ParkedResponder(string RunId, string AgentId, string DisplayName, string Responder, SenderIdentity Sender, bool IsShared);

    private TimeProvider Clock { get; } = clock ?? services?.GetService<TimeProvider>() ?? DefaultConversationClock.Instance;
    private ConversationId ConvId => ConversationSupport.ParseConvId(Id);
    private ConversationSupport Sup => _sup ??= new(services, Context, Brain, Id, redactor, Clock, _logger);
    private AccountId CallerAccount() => Context.Caller?.For?.Account is { Length: > 0 } a ? new AccountId(a) : new AccountId(Id.Brain.Value);

    internal static ConversationState MigrateState(ConversationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.SchemaVersion >= CurrentStateSchemaVersion)
        {
            return state;
        }

        return state with { SchemaVersion = CurrentStateSchemaVersion };
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (State.SchemaVersion < CurrentStateSchemaVersion)
        {
            var previousVersion = State.SchemaVersion;
            var migrated = MigrateState(State);
            _logger.LogInformation(
                "Migrating ConversationNeuron {ConversationKey} persisted state from schema v{PreviousVersion} to v{CurrentVersion}.",
                Id.FullKey(),
                previousVersion,
                CurrentStateSchemaVersion);
            await Store(migrated);
        }
        if (State.Members.Length > 0) { await Context.Wires.Ensure<FriendRemoved>(FriendsDefaults.Id(Id.Brain.Value)); }
        await Sup.SyncPersistedOffersAsync(State, cancellationToken);
        if (State.ActiveRun is { } open)
        {
            var closed = open with { Status = AgentRunStatus.Interrupted, EndedAt = Clock.GetUtcNow(), Error = "Activation ended before reply completed." };
            await CommitAsync(State with { ActiveRun = null, Replacing = null, Runs = ConversationSupport.KeepRun(State.Runs, closed) }, announce: true);
        }
    }

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        CancelWatchdog();
        _parkedResponder = null;
        Context.Timers.Stop(ResponderTimeoutTimerName);
        if (State.ActiveRun is { } open
            && _replies.TryGetValue(open.RunId, out var buf)
            && buf.Visible.Length > (open.Reply?.Length ?? 0))
        {
            await Store(State with { ActiveRun = open with { Reply = buf.Visible } });
        }
        await base.OnDeactivate(cause, cancellationToken);
    }

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (string.Equals(name, ResponderTimeoutTimerName, StringComparison.Ordinal))
        {
            await HandleResponderTimeoutAsync();
            return;
        }

        if (!string.Equals(name, WatchdogTimerName, StringComparison.Ordinal))
        {
            return;
        }

        var pending = _pendingWatchdog;
        CancelWatchdog();
        if (pending is null || HasReplyStarted(pending.EntryId, pending.RunId))
        {
            return;
        }

        DispatchWatchdog(pending);
    }

    private void DispatchWatchdog(PendingWatchdog pending)
    {
        var conversationKey = Id.FullKey();
        var agentId = !string.IsNullOrWhiteSpace(State.LeadAgentId)
            ? State.LeadAgentId.Trim().TrimStart('@')
            : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
        _logger.LogWarning(
            "2s Safe-Mode Watchdog triggered for conversation {ConversationKey}, entry {EntryId}: no BeginReply observed; invoking IAgentTurnEngine directly.",
            conversationKey,
            pending.EntryId.Value);

        // Dispatch onto the turn engine grain without blocking OnReminder (which is non-interleaving),
        // so callbacks (BeginReply, StreamDelta, CompleteReply, Stop) never deadlock against this reminder turn.
        using var moduleScope = Sup.OwnModuleIfForeign();
        var dispatch = Brain.Get<IAgentTurnEngine>().TriggerWatchdogTurnAsync(
            new AgentTurnRequest(agentId, conversationKey, pending.Text, pending.EntryId.Value, IsWatchdogFallback: true, ModelId: pending.ModelId, OriginPersonAccount: pending.Author));
        _ = dispatch.ContinueWith(
            t => _logger.LogWarning(t.Exception?.GetBaseException(), "2s Safe-Mode Watchdog fallback failed for {ConversationKey}.", conversationKey),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private async Task HandleResponderTimeoutAsync()
    {
        var parked = _parkedResponder;
        _parkedResponder = null;
        if (parked is null)
        {
            Context.Timers.Stop(ResponderTimeoutTimerName);
            return;
        }

        // Stop the timer only after acquiring the gate and committing, because disposing the grain timer
        // cancels the timer callback's CancellationToken in Orleans.
        await _writeGate.WaitAsync(CancellationToken.None);
        try
        {
            var open = State.ActiveRun is { } active && string.Equals(active.RunId, parked.RunId, StringComparison.Ordinal)
                ? active
                : null;
            if (open is null) { return; }
            var now = Clock.GetUtcNow();
            var agentParticipant = new Participant.Assistant(parked.AgentId);
            var closedRun = open with
            {
                Status = AgentRunStatus.Failed,
                EndedAt = now,
                Error = $"{parked.DisplayName} did not reply in time.",
                Failure = AgentFailure.TimedOut,
            };
            var notice = new Said(
                EntryIds.Reply(parked.RunId),
                agentParticipant,
                now,
                $"{parked.DisplayName} did not reply in time.",
                Sender: parked.Sender);
            var next = State with
            {
                PostureLocked = true,
                Participants = ConversationSupport.WithParticipants(State.Participants, agentParticipant),
                Log = ConversationLog.Append(State.Log, State.Revision + 1, notice),
                ActiveRun = null,
                Replacing = null,
                Runs = ConversationSupport.KeepRun(State.Runs, closedRun),
            };
            await CommitAsync(next, announce: true);
        }
        finally
        {
            _writeGate.Release();
            Context.Timers.Stop(ResponderTimeoutTimerName);
        }
        if (parked.IsShared) { await Sup.NudgeDirectoriesAsync(State); }
    }

    async Task<ContractState> IConversation.State(CancellationToken ct)
    {
        if (!IsSameBrainCaller()) { await Sup.RequireSeat(State, requireEditor: false); }
        else if (await Sup.TryImportLegacyAsync(State, CallerAccount()) is { } imported)
        {
            await _writeGate.WaitAsync(ct);
            try { await CommitAsync(imported.NextState, announce: imported.Announce); }
            finally { _writeGate.Release(); }
        }
        var blocked = State.Blocked || (IsSameBrainCaller() && await Sup.ActiveInterruptReasonAsync(State) is not null);
        var combinedLog = await ConversationCasPageStore.LoadCombinedLogAsync(State, Id.Brain, Sup.CasStore, ct: ct);
        return Sup.ToContractState(State, ConvId, _presence, _replies, combinedLog) with { Blocked = blocked };
    }

    public async Task<ConversationView> Read(long? sinceRevision = null)
    {
        await ((IConversation)this).State();
        return await Sup.BuildViewAsync(State, ConvId, _presence, _replies, sinceRevision, IsSameBrainCaller(), CallerAccount().Value);
    }

    public Task<ConversationEntry> PostUserMessage(string text, AttachmentRef[]? attachments = null, string? clientMessageId = null, CancellationToken ct = default)
        => PostUserMessageCoreAsync(text, model: null, attachments, clientMessageId, replyTo: null, ct);

    public async Task<string?> Say(string text, ModelId? model = null, AttachmentRef[]? attachments = null, string? messageId = null, EntryId? replyTo = null)
    {
        if (State.TrustPosture != ThreadTrustPosture.CrossBrainShared && await Sup.ActiveInterruptReasonAsync(State) is { } hold)
        { throw new InvalidOperationException("Blocked: " + hold); }
        var entry = await PostUserMessageCoreAsync(text, model, attachments, messageId, replyTo, CancellationToken.None);
        return State.TrustPosture == ThreadTrustPosture.CrossBrainShared ? null : EntryIds.RunOf(entry.Id);
    }

    private async Task<ConversationEntry> PostUserMessageCoreAsync(
        string text,
        ModelId? model,
        AttachmentRef[]? attachments,
        string? clientMessageId,
        EntryId? replyTo,
        CancellationToken ct)
    {
        var isShared = State.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        var author = isShared ? await Sup.RequireSeat(State, requireEditor: true) : RequireSameBrainOwner();
        if (!isShared && await Sup.TryImportLegacyAsync(State, CallerAccount()) is { } imported)
        {
            await _writeGate.WaitAsync(ct);
            try { await CommitAsync(imported.NextState, announce: imported.Announce); }
            finally { _writeGate.Release(); }
        }

        var callerBrain = IsSameBrainCaller() ? Id.Brain : RequireCaller().Brain;
        var prep = await Sup.PrepareUserMessageAsync(State, ConvId, author, IsSameBrainCaller(), callerBrain, text, attachments, clientMessageId, replyTo, MaxSayCharacters, model);
        if (prep.NextState is null) { return prep.Entry; }
        UserMessagePosted signal;
        await _writeGate.WaitAsync(ct);
        try
        {
            var said = (Said)prep.Entry;
            if (said.MessageId is { } mid && ConversationLog.SaidWithMessageId(State.Log, mid, said.By) is { } raced) { return raced; }
            var next = State with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(State.Participants, said.By), Log = ConversationLog.Append(State.Log, State.Revision + 1, said), HandoffLimitNotice = null };
            await CommitAsync(next, announce: true, activityText: prep.Activity);
            signal = prep.Signal! with { Revision = State.Revision };
        }
        finally { _writeGate.Release(); }
        await Publish(signal);
        await IndexHumanTurnMemoryAsync(prep.Entry, author, isShared);
        if (isShared)
        {
            await Sup.NudgeDirectoriesAsync(State);
            if (!string.IsNullOrWhiteSpace(signal.TargetAgentHandle))
            {
                if (FindResponderSeat(signal.TargetAgentHandle, isShared: true) is { } sharedResponder)
                {
                    await ParkResponderRunAsync(signal, sharedResponder, isShared: true, ct);
                }
                else
                {
                    RouteOrScheduleWatchdog(signal, isSharedRoomMention: true);
                }
            }
        }
        else if (FindResponderSeat(signal.TargetAgentHandle, isShared: false) is { } directResponder)
        {
            await ParkResponderRunAsync(signal, directResponder, isShared: false, ct);
        }
        else
        {
            RouteOrScheduleWatchdog(signal);
        }
        return prep.Entry;
    }

    private void RouteOrScheduleWatchdog(UserMessagePosted signal, bool isSharedRoomMention = false)
    {
        if (services?.GetService<IConversationTurnRouter>() is { } router)
        {
            using var moduleScope = Sup.OwnModuleIfForeign();
            router.DispatchTurn(
                Brain,
                Id.FullKey(),
                State.LeadAgentId,
                State.Agents.FirstOrDefault()?.AgentId,
                signal,
                Sup.DefaultAgentId,
                isSharedRoomMention);
            return;
        }

        ScheduleDefaultAgentWatchdog(signal, isSharedRoomMention);
    }

    private SeatedAgent? FindResponderSeat(string? targetAgentHandle, bool isShared)
    {
        var cleanTarget = targetAgentHandle?.Trim().TrimStart('@');
        if (!string.IsNullOrWhiteSpace(cleanTarget))
        {
            var matched = State.Agents.FirstOrDefault(a =>
                string.Equals(a.AgentId, cleanTarget, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a.Definition.Handle?.TrimStart('@'), cleanTarget, StringComparison.OrdinalIgnoreCase));
            return matched is { Definition.Responder.Length: > 0 } ? matched : null;
        }

        if (isShared)
        {
            return null;
        }

        var leadId = !string.IsNullOrWhiteSpace(State.LeadAgentId) ? State.LeadAgentId.Trim().TrimStart('@') : null;
        var primary = (leadId is not null
            ? State.Agents.FirstOrDefault(a => string.Equals(a.AgentId, leadId, StringComparison.OrdinalIgnoreCase))
            : null) ?? State.Agents.FirstOrDefault();
        return primary is { Definition.Responder.Length: > 0 } ? primary : null;
    }

    private async Task ParkResponderRunAsync(UserMessagePosted signal, SeatedAgent seated, bool isShared, CancellationToken ct)
    {
        var responder = seated.Definition.Responder!;
        var runId = EntryIds.RunOf(signal.EntryId) ?? Guid.NewGuid().ToString("N");
        var displayName = string.IsNullOrWhiteSpace(seated.Definition.DisplayName) ? seated.AgentId : seated.Definition.DisplayName;
        var sender = new SenderIdentity(seated.AgentId, displayName, SenderKind.Agent, RoomScoped: isShared);
        var activeRun = new AgentRun(runId, AgentRunStatus.Running, signal.Text, Clock.GetUtcNow())
        {
            TraceId = TraceContext.Current?.TraceId,
        };

        await _writeGate.WaitAsync(ct);
        try
        {
            CancelWatchdog();
            _parkedResponder = new ParkedResponder(runId, seated.AgentId, displayName, responder, sender, isShared);
            await CommitAsync(State with { PostureLocked = true, ActiveRun = activeRun }, announce: true);
        }
        finally { _writeGate.Release(); }

        Context.Timers.Start(ResponderTimeoutTimerName, seated.Definition.Timeout, period: null);
        try
        {
            using var _ = Sup.OwnModuleIfForeign();
            await Publish(new ReplyRequested(ConvId, signal.EntryId, signal.Text, runId, seated.AgentId));
        }
        catch (Exception error)
        {
            _logger.LogWarning(error, "ReplyRequested signal delivery failed for entry {Entry}.", signal.EntryId.Value);
        }
    }

    private void ScheduleDefaultAgentWatchdog(UserMessagePosted signal, bool isSharedRoomMention = false)
    {
        if (signal.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal)
            || signal.EntryId.Value.StartsWith("voice/", StringComparison.Ordinal))
        {
            return;
        }

        // Pure SQLite memory archive uploads (empty prompt or "import...") are handled deterministically in-process by MemoryIngestionNeuron.
        if (!isSharedRoomMention
            && signal.Attachments is { Length: > 0 } atts
            && atts.All(static a => Attachments.AttachmentValidator.IsSqliteMediaType(a.MediaType))
            && (string.IsNullOrWhiteSpace(signal.Text) || signal.Text.Contains("import", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        if (!isSharedRoomMention && State.Agents.Length > 0 && State.Agents.All(static a => !string.IsNullOrWhiteSpace(a.Definition.Responder)))
        {
            return;
        }

        var defaultAgent = !string.IsNullOrWhiteSpace(State.LeadAgentId)
            ? State.LeadAgentId.Trim().TrimStart('@')
            : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
        var target = signal.TargetAgentHandle?.Trim().TrimStart('@');
        if (!isSharedRoomMention && !string.IsNullOrWhiteSpace(target) && !string.Equals(target, defaultAgent, StringComparison.OrdinalIgnoreCase)) { return; }

        CancelWatchdog();
        var pending = new PendingWatchdog(signal.EntryId, EntryIds.RunOf(signal.EntryId), signal.Text, signal.ModelId, signal.AuthorAccount);
        _pendingWatchdog = pending;
        Context.Timers.Start(WatchdogTimerName, WatchdogDelay, period: null, keepAlive: true);
    }

    public Task CheckWatchdogAsync(EntryId entryId, CancellationToken ct = default)
    {
        _ = ct;
        RequireSameBrain();
        if (_pendingWatchdog is { } pending && pending.EntryId == entryId)
        {
            CancelWatchdog();
            if (!HasReplyStarted(pending.EntryId, pending.RunId))
            {
                DispatchWatchdog(pending);
            }
        }
        return Task.CompletedTask;
    }

    private void TrackStartedReply(string id)
    {
        if (_startedReplies.Add(id))
        {
            _startedRepliesOrder.Enqueue(id);
            while (_startedRepliesOrder.Count > MaxTrackedStartedReplies)
            {
                _startedReplies.Remove(_startedRepliesOrder.Dequeue());
            }
        }
    }

    private void CancelWatchdog()
    {
        _pendingWatchdog = null;
        Context.Timers.Stop(WatchdogTimerName);
    }

    private bool HasReplyStarted(EntryId entryId, string? runId)
    {
        if (_startedReplies.Contains(entryId.Value)) { return true; }
        if (!string.IsNullOrWhiteSpace(runId) && _startedReplies.Contains(runId)) { return true; }
        if (State.ActiveRun is { } active && !string.IsNullOrWhiteSpace(runId) && string.Equals(active.RunId, runId, StringComparison.Ordinal)) { return true; }
        if (!string.IsNullOrWhiteSpace(runId))
        {
            var replyEntryId = EntryIds.Reply(runId);
            if (State.Log.Any(item => item.Entry.Id == replyEntryId)) { return true; }
        }
        return false;
    }

    public async Task<ReplyHandle> BeginReply(string agentHandle, string? inReplyToId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        RequireSameBrain();
        var cleanHandle = agentHandle.Trim();
        var replyId = !string.IsNullOrWhiteSpace(inReplyToId) && EntryIds.RunOf(new EntryId(inReplyToId.Trim())) is { } parsed ? parsed : Guid.NewGuid().ToString("N");
        var entryId = EntryIds.Reply(replyId);
        await _writeGate.WaitAsync(ct);
        try
        {
            CancelWatchdog();
            var (nextState, startedHandle, preCancelled) = AgentRunLifecycle.Begin(
                State,
                replyId,
                entryId,
                cleanHandle,
                Clock.GetUtcNow(),
                TraceContext.Current?.TraceId);
            if (preCancelled)
            {
                return startedHandle;
            }

            TrackStartedReply(replyId);
            if (!string.IsNullOrWhiteSpace(inReplyToId)) { TrackStartedReply(inReplyToId.Trim()); }
            _replies[replyId] = new ConversationSupport.ReplyBuffer(cleanHandle, entryId);
            await CommitAsync(nextState, announce: true);
            return new ReplyHandle(replyId, entryId, cleanHandle, State.Revision);
        }
        finally { _writeGate.Release(); }
    }

    public async Task<TurnSlice> BeginTurnSlice(string agentHandle, string? inReplyToId = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        RequireSameBrain();

        if (State.TrustPosture != ThreadTrustPosture.CrossBrainShared && await Sup.TryImportLegacyAsync(State, CallerAccount()) is { } imported)
        {
            await _writeGate.WaitAsync(ct);
            try { await CommitAsync(imported.NextState, announce: imported.Announce); }
            finally { _writeGate.Release(); }
        }

        var cleanHandle = agentHandle.Trim();
        var token = cleanHandle.TrimStart('@');
        var replyId = !string.IsNullOrWhiteSpace(inReplyToId) && EntryIds.RunOf(new EntryId(inReplyToId.Trim())) is { } parsed ? parsed : Guid.NewGuid().ToString("N");
        var entryId = EntryIds.Reply(replyId);

        await _writeGate.WaitAsync(ct);
        try
        {
            CancelWatchdog();
            var priorRevision = State.Revision;
            var seated = State.Agents.FirstOrDefault(a =>
                string.Equals(a.AgentId, token, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a.Definition.Handle?.TrimStart('@'), token, StringComparison.OrdinalIgnoreCase))?.Definition;

            var currentSaid = !string.IsNullOrWhiteSpace(inReplyToId)
                ? State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && string.Equals(s.Id.Value, inReplyToId.Trim(), StringComparison.Ordinal))
                : null;

            if (!string.IsNullOrWhiteSpace(inReplyToId) && State.Log.Any(item => item.Entry.Id == entryId))
            {
                return new TurnSlice(
                    new ReplyHandle(replyId, entryId, cleanHandle, priorRevision),
                    priorRevision,
                    State.TrustPosture,
                    State.Title,
                    seated,
                    currentSaid,
                    LatestSummary: null,
                    SummaryUpTo: null,
                    PostSummaryEntries: [],
                    AlreadyAnswered: true);
            }

            var summaryIndex = ConversationLog.LastSummaryIndex(State.Log);
            string? latestSummary = null;
            EntryId? summaryUpTo = null;
            var startIndex = 0;
            if (summaryIndex >= 0 && State.Log[summaryIndex].Entry is Summarized sum)
            {
                latestSummary = sum.Summary;
                summaryUpTo = sum.UpTo;
                startIndex = ConversationLog.CoveredEndIndex(State.Log, summaryIndex) + 1;
            }

            var postSummary = new List<ConversationEntry>(Math.Max(0, State.Log.Length - startIndex));
            for (var i = startIndex; i < State.Log.Length; i++)
            {
                var entry = State.Log[i].Entry;
                if (entry is Summarized)
                {
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(inReplyToId) && string.Equals(entry.Id.Value, inReplyToId.Trim(), StringComparison.Ordinal))
                {
                    continue;
                }
                postSummary.Add(entry);
            }

            var (nextState, startedHandle, preCancelled) = AgentRunLifecycle.Begin(
                State,
                replyId,
                entryId,
                cleanHandle,
                Clock.GetUtcNow(),
                TraceContext.Current?.TraceId);
            if (preCancelled)
            {
                return new TurnSlice(
                    startedHandle,
                    priorRevision,
                    State.TrustPosture,
                    State.Title,
                    seated,
                    currentSaid,
                    latestSummary,
                    summaryUpTo,
                    [.. postSummary]);
            }

            TrackStartedReply(replyId);
            if (!string.IsNullOrWhiteSpace(inReplyToId)) { TrackStartedReply(inReplyToId.Trim()); }
            _replies[replyId] = new ConversationSupport.ReplyBuffer(cleanHandle, entryId);
            await CommitAsync(nextState, announce: true);
            return new TurnSlice(
                new ReplyHandle(replyId, entryId, cleanHandle, State.Revision),
                priorRevision,
                State.TrustPosture,
                State.Title,
                seated,
                currentSaid,
                latestSummary,
                summaryUpTo,
                [.. postSummary]);
        }
        finally { _writeGate.Release(); }
    }

    public async Task AppendCompactionCheckpoint(string agentHandle, EntryId upTo, string summaryMarkdown, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(summaryMarkdown) || string.IsNullOrWhiteSpace(upTo.Value))
        {
            return;
        }

        var cleanAgent = string.IsNullOrWhiteSpace(agentHandle) ? Sup.DefaultAgentId : agentHandle.Trim().TrimStart('@');
        var maskedSummary = await Sup.Mask(summaryMarkdown.Trim());
        if (string.IsNullOrWhiteSpace(maskedSummary))
        {
            return;
        }

        await _writeGate.WaitAsync(ct);
        try
        {
            if (!State.Log.Any(item => item.Entry.Id == upTo))
            {
                return;
            }

            var lastSummaryIndex = ConversationLog.LastSummaryIndex(State.Log);
            if (lastSummaryIndex >= 0 && State.Log[lastSummaryIndex].Entry is Summarized existing && existing.UpTo == upTo)
            {
                return;
            }

            var summaryEntry = new Summarized(
                EntryIds.Summary(Guid.NewGuid().ToString("N")),
                new Participant.Assistant(cleanAgent),
                Clock.GetUtcNow(),
                maskedSummary,
                upTo);
            var next = State with
            {
                Log = ConversationLog.Append(State.Log, State.Revision + 1, summaryEntry),
            };
            await CommitAsync(next, announce: false);
        }
        finally { _writeGate.Release(); }
    }

    public async Task StreamDelta(string replyId, string textDelta, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        RequireSameBrain();
        if (string.IsNullOrEmpty(textDelta) || AgentRunLifecycle.IsTombstoned(State, replyId)) { return; }
        var buf = _replies.TryGetValue(replyId, out var found) ? found : (_replies[replyId] = new ConversationSupport.ReplyBuffer(Sup.DefaultAgentId, EntryIds.Reply(replyId)));
        var holdback = buf.Holdback ??= await Sup.TailLength();
        var at = buf.StreamedLength;
        var delta = await buf.AppendAndMaskSafeDeltaAsync(textDelta, holdback, Sup.Mask);
        if (delta.Length == 0 || AgentRunLifecycle.IsTombstoned(State, replyId)) { return; }
        await PublishEphemeral(new TextDelta(ConvId, buf.EntryId, delta) { At = at });
    }

    public async Task CompleteReply(string replyId, UiCardPayload[]? cards = null, string? singleTool = null, CancellationToken ct = default, string? modelId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        RequireSameBrain();
        _replies.Remove(replyId, out var buf);
        if (AgentRunLifecycle.IsTombstoned(State, replyId))
        {
            return;
        }
        string masked;
        if (buf is not null)
        {
            var at = buf.StreamedLength;
            var (fullMasked, tail) = await buf.FlushAsync(Sup.Mask);
            masked = fullMasked;
            if (tail.Length > 0 && !AgentRunLifecycle.IsTombstoned(State, replyId))
            {
                await PublishEphemeral(new TextDelta(ConvId, buf.EntryId, tail) { At = at });
            }
        }
        else
        {
            masked = await Sup.Mask(State.ActiveRun?.Reply ?? string.Empty);
        }
        ModelId? model = !string.IsNullOrWhiteSpace(modelId) ? new ModelId(modelId.Trim()) : null;
        await CommitAssistantReplyAsync(replyId, buf?.EntryId ?? EntryIds.Reply(replyId), buf?.AgentHandle ?? Sup.DefaultAgentId, masked, model, Visibility.Everyone, cards, State.Replacing, singleTool, ct, requireOpenOrFreshRun: true);
    }

    public async Task AttachGiReceipt(string replyId, GiTurnReceipt receipt, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ArgumentNullException.ThrowIfNull(receipt);
        RequireSameBrain();

        var cleanId = replyId.Trim();
        var replyEntryId = EntryIds.Reply(cleanId);

        await _writeGate.WaitAsync(ct);
        try
        {
            var updated = false;
            var newLog = new LoggedEntry[State.Log.Length];
            for (var i = 0; i < State.Log.Length; i++)
            {
                var item = State.Log[i];
                if (item.Entry is Said said && (said.Id == replyEntryId || string.Equals(said.Id.Value, cleanId, StringComparison.Ordinal)))
                {
                    newLog[i] = item with { Entry = said with { GiReceipt = receipt } };
                    updated = true;
                }
                else
                {
                    newLog[i] = item;
                }
            }

            if (updated)
            {
                await CommitAsync(State with { Log = newLog }, announce: true);
                return;
            }

            if (_replies.ContainsKey(cleanId)
                || (State.ActiveRun is { } active && string.Equals(active.RunId, cleanId, StringComparison.Ordinal)))
            {
                _pendingGiReceipts[cleanId] = receipt;
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task FailReply(string replyId, string error, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        RequireSameBrain();
        _replies.Remove(replyId);
        await _writeGate.WaitAsync(ct);
        try
        {
            var (next, applied) = AgentRunLifecycle.TryFail(State, replyId, error, Clock.GetUtcNow());
            if (applied)
            {
                await CommitAsync(next, announce: true);
            }
        }
        finally { _writeGate.Release(); }
    }

    public async Task RecordToolCall(string replyId, string callId, string toolName, string argumentsJson, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        RequireSameBrain();
        await _writeGate.WaitAsync(ct);
        try
        {
            var hasBuf = _replies.TryGetValue(replyId, out var buf);
            var agent = new Participant.Assistant(hasBuf ? buf!.AgentHandle : Sup.DefaultAgentId);
            var maskedArgs = await Sup.Mask(argumentsJson ?? "{}");
            var entry = new Called(EntryIds.Call(replyId, callId), agent, Clock.GetUtcNow(), toolName, maskedArgs);
            var activeRun = State.ActiveRun is { } open && string.Equals(open.RunId, replyId, StringComparison.Ordinal) && buf is not null && buf.Visible.Length > (open.Reply?.Length ?? 0)
                ? open with { Reply = buf.Visible }
                : State.ActiveRun;
            var next = State with { ActiveRun = activeRun, Log = ConversationLog.Append(State.Log, State.Revision + 1, entry) };
            await CommitAsync(next, announce: true);
        }
        finally { _writeGate.Release(); }
    }

    public async Task RecordToolResult(string replyId, string callId, string toolName, string resultJson, bool ok, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        RequireSameBrain();
        await _writeGate.WaitAsync(ct);
        try
        {
            var hasBuf = _replies.TryGetValue(replyId, out var buf);
            buf?.Holdback = null;
            var agent = new Participant.Assistant(hasBuf ? buf!.AgentHandle : Sup.DefaultAgentId);
            var maskedResult = await Sup.Mask(resultJson ?? "{}");
            var entry = new Returned(EntryIds.Result(replyId, callId), agent, Clock.GetUtcNow(), toolName, maskedResult, ok, null);
            var next = State with { Log = ConversationLog.Append(State.Log, State.Revision + 1, entry) };
            await CommitAsync(next, announce: true);
        }
        finally { _writeGate.Release(); }
    }

    public async Task<ConversationEntry> PostReply(string agentHandle, string text, UiCardPayload[]? cards = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        if (string.IsNullOrWhiteSpace(text) && cards is not { Length: > 0 }) { throw new ArgumentException("Reply requires text or cards.", nameof(text)); }
        RequireSameBrain();
        var replyId = Guid.NewGuid().ToString("N");
        return await CommitAssistantReplyAsync(replyId, EntryIds.Reply(replyId), agentHandle.Trim(), await Sup.Mask(text ?? string.Empty), model: null, Visibility.Everyone, cards, replaces: null, singleTool: null, ct);
    }

    public async Task Post(string text, string id, Visibility visibility = Visibility.Everyone, string? runId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        RequireSameBrain();
        var entryId = EntryIds.Post(id);
        if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }

        if (!string.IsNullOrWhiteSpace(runId))
        {
            var trimmedRunId = runId.Trim();
            var parked = _parkedResponder;
            if (parked is null || !string.Equals(parked.RunId, trimmedRunId, StringComparison.Ordinal))
            {
                if (State.Runs.Any(r => string.Equals(r.RunId, trimmedRunId, StringComparison.Ordinal)))
                {
                    return;
                }
                throw new UnauthorizedAccessException("Only the seated responder for a parked run may reply to it.");
            }

            if (RequireCaller().Actor is not Actor.App app || !string.Equals(app.Key, parked.Responder, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException($"Caller is not authorized to reply for responder seat '{parked.AgentId}'.");
            }

            _parkedResponder = null;
            Context.Timers.Stop(ResponderTimeoutTimerName);
            await CommitAssistantReplyAsync(parked.RunId, entryId, parked.AgentId, await Sup.Mask(text), model: null, visibility, cards: null, replaces: null, singleTool: null, CancellationToken.None);
            return;
        }

        if (State.ActiveRun is not null)
        {
            throw new InvalidOperationException("The conversation is answering; post again when the run ends.");
        }

        await CommitAssistantReplyAsync("post/" + id, entryId, State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId, await Sup.Mask(text), model: null, visibility, cards: null, replaces: null, singleTool: null, CancellationToken.None);
    }

    public async Task PostCallSummary(CallSummaryDto summary, string id, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        RequireSameBrain();

        var entryId = EntryIds.Post(id.Trim());
        var modeLabel = string.Equals(summary.Mode, "video", StringComparison.OrdinalIgnoreCase) ? "Video call" : "Voice call";
        var duration = TimeSpan.FromSeconds(Math.Max(1, summary.DurationSeconds));
        var minutes = (int)duration.TotalMinutes;
        var length = minutes > 0 ? $"{minutes} min {duration.Seconds:00} s" : $"{Math.Max(1, duration.Seconds)} s";
        var fallbackText = $"{modeLabel} · {length}";
        var agentId = State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId;
        var senderName = State.Agents.FirstOrDefault()?.Definition.DisplayName ?? agentId;

        await _writeGate.WaitAsync(ct);
        try
        {
            if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }
            var assistant = new Participant.Assistant(agentId);
            var said = new Said(
                entryId,
                assistant,
                summary.EndedAt != default ? summary.EndedAt : Clock.GetUtcNow(),
                fallbackText,
                Sender: new SenderIdentity(agentId, senderName, SenderKind.Agent),
                Visible: Visibility.Everyone,
                CallSummary: summary);
            var next = State with
            {
                PostureLocked = true,
                Participants = ConversationSupport.WithParticipants(State.Participants, assistant),
                Log = ConversationLog.Append(State.Log, State.Revision + 1, said),
            };
            await CommitAsync(next, announce: true, activityText: fallbackText);
        }
        finally { _writeGate.Release(); }
    }

    public async Task Voiced(string heard, string reply, ModelId model, string id)
    {
        if (Context.Caller is { Actor: not Actor.Person })
        { throw new RuleViolationException(new Rejected("voiced", ["person-only"], ["Only a person participating in the conversation may record a voice exchange."])); }
        RequireSameBrain();
        if (State.ActiveRun is not null) { throw new InvalidOperationException("The conversation is answering; wait until the active run completes."); }
        (ConversationState NextState, UserMessagePosted UserSignal, AssistantReplyPosted ReplySignal, string Activity)? voiced;
        await _writeGate.WaitAsync();
        try
        {
            voiced = await Sup.PrepareVoicedAsync(State, ConvId, CallerAccount(), heard, reply, model, id);
            if (voiced is null) { return; }
            await CommitAsync(voiced.Value.NextState, announce: true, activityText: voiced.Value.Activity);
        }
        finally { _writeGate.Release(); }
        await Publish(voiced.Value.UserSignal);
        await Publish(voiced.Value.ReplySignal);
    }

    public async Task Stop()
    {
        RequireSameBrain();
        string? cancelledRunId = null;
        await _writeGate.WaitAsync();
        try
        {
            var pendingRunId = _pendingWatchdog?.RunId;
            CancelWatchdog();
            _parkedResponder = null;
            Context.Timers.Stop(ResponderTimeoutTimerName);
            string? partialReply = State.ActiveRun?.Reply;
            if (State.ActiveRun is { } open && _replies.Remove(open.RunId, out var buf) && buf.Raw.Length > 0)
            {
                partialReply = (await buf.FlushAsync(Sup.Mask)).FullMasked;
            }
            var (next, stoppedId, changed) = AgentRunLifecycle.Stop(State, pendingRunId, partialReply, Clock.GetUtcNow());
            cancelledRunId = stoppedId;
            if (changed)
            {
                await CommitAsync(next, announce: true);
            }
        }
        finally { _writeGate.Release(); }
        if (cancelledRunId is not null)
        {
            try { await Brain.Get<IAgentTurnEngine>().CancelTurnAsync(cancelledRunId); }
            catch (Exception error) { _logger.LogDebug(error, "CancelTurnAsync failed for {RunId}.", cancelledRunId); }
        }
    }

    public async Task<string> Regenerate(EntryId reply)
    {
        RequireSameBrain();
        var targetRunId = EntryIds.RunOf(reply);
        if (string.IsNullOrEmpty(targetRunId) || reply != EntryIds.Reply(targetRunId)) { throw new ArgumentException("Regenerate requires a reply entry id.", nameof(reply)); }
        await Sup.EnforceTrialTurnPolicyAsync();
        var newRunId = Guid.NewGuid().ToString("N");
        UserMessagePosted signal;
        await _writeGate.WaitAsync();
        try
        {
            var latestRun = State.Runs.LastOrDefault(static r => !r.Posted);
            if (latestRun is null || !string.Equals(latestRun.RunId, targetRunId, StringComparison.Ordinal) || ConversationLog.IsSuperseded(State.Log, reply))
            { throw new InvalidOperationException("Only the latest run's reply can be regenerated."); }
            var promptEntry = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && s.By is Participant.Human);
            await CommitAsync(State with { Replacing = reply }, announce: false);
            signal = new UserMessagePosted(ConvId, EntryIds.Said(newRunId), promptEntry?.Text ?? latestRun.UserText, CallerAccount().Value, State.TrustPosture, State.Revision);
        }
        finally { _writeGate.Release(); }
        await Publish(signal);
        RouteOrScheduleWatchdog(signal);
        return newRunId;
    }

    public async Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null)
    {
        RequireSameBrain();
        ConversationSupport.ValidateKindMatchesPosture(posture, kind);
        await _writeGate.WaitAsync();
        try
        {
            if (ConversationSupport.IsPostureLocked(State) && State.TrustPosture != posture)
            { throw new InvalidOperationException($"ThreadTrustPosture is immutable after creation and cannot be changed from '{State.TrustPosture}' to '{posture}'."); }
            await CommitAsync(State with { TrustPosture = posture, Kind = kind, PostureLocked = true, Title = string.IsNullOrWhiteSpace(title) ? State.Title : title.Trim(), LeadAgentId = string.IsNullOrWhiteSpace(leadAgentId) ? State.LeadAgentId : leadAgentId.Trim() }, announce: false);
        }
        finally { _writeGate.Release(); }
    }

    public async Task Rename(string title, CancellationToken ct = default)
    {
        RequireSameBrain();
        var validTitle = Threads.ValidTitle(title);
        await _writeGate.WaitAsync(ct);
        try { await CommitAsync(State with { Title = validTitle }, announce: true); }
        finally { _writeGate.Release(); }
    }

    public async Task Archive(bool archived = true, CancellationToken ct = default)
    {
        RequireSameBrain();
        await _writeGate.WaitAsync(ct);
        try { await CommitAsync(State with { Archived = archived }, announce: true); }
        finally { _writeGate.Release(); }
    }

    public async Task Seat(string agentId, AgentDefinition definition)
    {
        RequireSameBrain();
        string[] contextsToWire = [];
        await _writeGate.WaitAsync();
        try
        {
            if (ConversationSupport.PrepareSeat(State, agentId, definition, RequireCaller().HumanPresent) is { } next)
            {
                await CommitAsync(next, announce: true);
                contextsToWire = next.Agents.SelectMany(static a => a.Definition.Contexts).Distinct(StringComparer.Ordinal).ToArray();
            }
        }
        finally { _writeGate.Release(); }

        if (Context.ClassOf("agent-context") is not null)
        {
            foreach (var key in contextsToWire)
            {
                await Context.Wires.Ensure<ContextUpdated>(ConversationSupport.NormalizeContextNeuronId(Id.Brain, key));
            }
        }
    }

    [On]
    public async Task On(ContextUpdated updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        if (updated.Ignored || State.ActiveRun is null) { return; }
        if (await Sup.ActiveInterruptReasonAsync(State) is not null)
        {
            await Stop();
        }
    }

    public Task<AgentDefinition?> ReadSeatedAgent(string agentId, CancellationToken ct = default)
    {
        RequireSameBrain();
        if (string.IsNullOrWhiteSpace(agentId)) { return Task.FromResult<AgentDefinition?>(null); }
        var token = agentId.Trim().TrimStart('@');
        var match = State.Agents.FirstOrDefault(a =>
            string.Equals(a.AgentId, token, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.Definition.Handle?.TrimStart('@'), token, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(match?.Definition);
    }

    public async Task Invite(AccountId friend, BrainId? friendBrain = null, Role role = Role.Editor)
    {
        RequireSameBrain();
        BrainId targetBrain;
        string? title;
        ThreadKind kind;
        await _writeGate.WaitAsync();
        try
        {
            var (next, invitedBrain) = await Sup.InviteAsync(State, friend, friendBrain, role);
            await CommitAsync(next, announce: false);
            targetBrain = invitedBrain;
            title = State.Title;
            kind = State.Kind;
        }
        finally { _writeGate.Release(); }
        if (kind == ThreadKind.DirectPerson && targetBrain != Id.Brain)
        {
            title = await Sup.ResolveHostDisplayNameAsync() ?? title;
        }
        await Sup.DirectoryOf(targetBrain).Invited(Id, title, kind);
    }

    public async Task RemoveMember(AccountId account)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Value);
        var removedBrain = State.Members
            .FirstOrDefault(member => string.Equals(member.Account, account.Value, StringComparison.Ordinal))?.Brain;
        await _writeGate.WaitAsync();
        try
        {
            if (await Sup.RevokeMemberAsync(State, account.Value) is { } next)
            {
                await CommitAsync(next, announce: true);
            }
        }
        finally { _writeGate.Release(); }
        if (removedBrain is { } brain && brain != Id.Brain)
        {
            await Sup.DirectoryOf(brain).Removed(Id);
        }
        await Sup.NudgeDirectoriesAsync(State);
    }

    public async Task Pin(string screenType, string screenKey = "default")
    {
        RequireSameBrain();
        var changed = false;
        await _writeGate.WaitAsync();
        try
        {
            if (await Sup.PinAsync(State, screenType, screenKey) is { } next)
            {
                await CommitAsync(next, announce: true);
                changed = true;
            }
        }
        finally { _writeGate.Release(); }
        if (changed) { await Sup.NudgeDirectoriesAsync(State); }
    }

    public async Task<PublishedView> Act(string screenType, string screenKey, Command command)
    {
        var view = await Sup.ActAsync(State, screenType, screenKey, command);
        await _writeGate.WaitAsync();
        try { await CommitAsync(State, announce: true); }
        finally { _writeGate.Release(); }
        await Sup.NudgeDirectoriesAsync(State);
        return view;
    }

    public async Task Here() => _presence[await Sup.RequireSeat(State, requireEditor: false)] = Clock.GetUtcNow();

    public async Task SetTyping(bool isTyping, CancellationToken ct = default)
    {
        _ = ct;
        var account = await Sup.RequireSeat(State, requireEditor: false);
        _presence[account] = Clock.GetUtcNow();
        await PublishEphemeral(new ConversationTyping(ConvId, account, isTyping));
    }

    public async Task Leave()
    {
        var account = await Sup.RequireSeat(State, requireEditor: false);
        _presence.Remove(account);
        if (IsSameBrainCaller()) { return; }
        await _writeGate.WaitAsync();
        try
        {
            if (await Sup.RevokeMemberAsync(State, account) is { } next) { await CommitAsync(next, announce: true); }
        }
        finally { _writeGate.Release(); }
        await Sup.NudgeDirectoriesAsync(State);
    }

    public async Task React(EntryId target, string emoji, bool remove = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
        var clean = emoji.Trim();
        if (clean.Length > ConversationEdits.MaxEmojiCharacters) { throw new ArgumentException($"Reaction emoji cannot exceed {ConversationEdits.MaxEmojiCharacters} characters.", nameof(emoji)); }
        await CommitEntryMutationAsync(target, (said, account) => ConversationEdits.ApplyReactionToSaid(said, clean, account, remove));
    }

    public async Task Edit(EntryId target, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var trimmed = text.Trim();
        if (trimmed.Length > MaxSayCharacters) { throw new ArgumentOutOfRangeException(nameof(text), $"Message exceeds the {MaxSayCharacters}-character limit."); }
        var masked = await Sup.Mask(trimmed);
        await CommitEntryMutationAsync(target, (said, account) => ConversationEdits.ApplyEditToSaid(said, masked, account, Clock.GetUtcNow()));
    }

    public Task Delete(EntryId target)
        => CommitEntryMutationAsync(target, (said, account) => ConversationEdits.ApplyDeleteToSaid(said, account, IsSameBrainCaller(), Clock.GetUtcNow()));

    public async Task NotifyCallActivity(string roomId, bool active, bool videoEnabled = false, string? hostBrain = null, CancellationToken ct = default)
    {
        _ = ct;
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        if (!IsSameBrainCaller())
        {
            await Sup.RequireSeat(State, requireEditor: false);
        }
        var callerBrain = IsSameBrainCaller() ? Id.Brain : RequireCaller().Brain;
        await Sup.NotifyCallActivityAsync(State, callerBrain, roomId.Trim(), active, videoEnabled, hostBrain);
    }

    [On]
    public async Task On(FriendRemoved removed)
    {
        ArgumentNullException.ThrowIfNull(removed);
        _presence.Remove(removed.Account.Value);
        await _writeGate.WaitAsync();
        try
        {
            if (await Sup.RevokeMemberAsync(State, removed.Account.Value) is { } next) { await CommitAsync(next, announce: false); }
        }
        finally { _writeGate.Release(); }
    }

    private async Task CommitEntryMutationAsync(EntryId target, Func<Said, string, Said> transform)
    {
        var account = await Sup.RequireSeat(State, requireEditor: true);
        await _writeGate.WaitAsync();
        try
        {
            var (mutated, _) = await ConversationCasPageStore.MutateEntryAcrossPagesAsync(
                State,
                Id.Brain,
                Sup.CasStore,
                target,
                State.Revision + 1,
                said => transform(said, account));
            await CommitAsync(mutated, announce: true);
        }
        finally { _writeGate.Release(); }
        if (State.TrustPosture == ThreadTrustPosture.CrossBrainShared) { await Sup.NudgeDirectoriesAsync(State); }
    }

    private async Task<ConversationEntry> CommitAssistantReplyAsync(
        string replyId,
        EntryId entryId,
        string agentHandle,
        string maskedText,
        ModelId? model,
        Visibility visibility,
        UiCardPayload[]? cards,
        EntryId? replaces,
        string? singleTool,
        CancellationToken ct,
        bool requireOpenOrFreshRun = false)
    {
        ConversationEntry entry;
        AssistantReplyPosted? signal;
        string userText;
        ThreadTrustPosture posture;
        await _writeGate.WaitAsync(ct);
        try
        {
            if (AgentRunLifecycle.IsTombstoned(State, replyId)
                || (requireOpenOrFreshRun && State.ActiveRun is { } active && !string.Equals(active.RunId, replyId, StringComparison.Ordinal))
                || (requireOpenOrFreshRun && State.ActiveRun is null))
            {
                return new Said(entryId, new Participant.Assistant(agentHandle), Clock.GetUtcNow(), string.Empty);
            }

            userText = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && s.By is Participant.Human)?.Text
                ?? State.ActiveRun?.UserText
                ?? string.Empty;
            var (next, builtEntry, builtSignal) = Sup.PrepareAssistantReply(State, ConvId, replyId, entryId, agentHandle, maskedText, model, visibility, cards, replaces);
            if (_pendingGiReceipts.Remove(replyId, out var pendingReceipt) && builtEntry is Said builtSaid)
            {
                var patchedSaid = builtSaid with { GiReceipt = pendingReceipt };
                var patchedLog = next.Log.ToArray();
                for (var i = patchedLog.Length - 1; i >= 0; i--)
                {
                    if (patchedLog[i].Entry.Id == builtSaid.Id)
                    {
                        patchedLog[i] = patchedLog[i] with { Entry = patchedSaid };
                        break;
                    }
                }
                next = next with { Log = patchedLog };
                builtEntry = patchedSaid;
            }
            await CommitAsync(next, announce: true);
            entry = builtEntry;
            signal = builtSignal;
            posture = State.TrustPosture;
        }
        finally { _writeGate.Release(); }

        if (signal is not null) { await Publish(signal); }
        if (posture != ThreadTrustPosture.CrossBrainShared && (!string.IsNullOrWhiteSpace(userText) || !string.IsNullOrWhiteSpace(maskedText)))
        {
            var normalizedAgent = string.IsNullOrWhiteSpace(agentHandle) ? Sup.DefaultAgentId : agentHandle.Trim().TrimStart('@');
            var settled = new TurnSettled(
                ConvId.Value,
                replyId,
                normalizedAgent,
                TurnSettled.Clip(userText),
                TurnSettled.Clip(maskedText))
            {
                MemoryScopeKey = $"memory/bots/{normalizedAgent.ToLowerInvariant()}",
                SingleTool = string.IsNullOrWhiteSpace(singleTool) ? null : singleTool.Trim(),
            };
            await Publish(settled);
        }
        if (posture == ThreadTrustPosture.CrossBrainShared)
        {
            await IndexSharedAssistantReplyMemoryAsync(replyId, agentHandle, maskedText);
            await Sup.NudgeDirectoriesAsync(State);
        }
        return entry;
    }

    private async Task IndexHumanTurnMemoryAsync(ConversationEntry entry, string authorAccount, bool isShared)
    {
        if (entry is not Said { Text.Length: > 0 } said || Context.ClassOf("ai.personal-memory") is null) { return; }
        var title = !string.IsNullOrWhiteSpace(State.Title) ? State.Title! : (isShared ? "Shared Conversation" : $"Chat with {Sup.DefaultAgentId}");
        var participants = ResolveThreadParticipantNames(authorAccount);
        if (!isShared)
        {
            // Owner-trusted solo turns consolidate once on TurnSettled (MemoryConsolidationNeuron -> IPersonalMemory.RecordEpisode)
            // so the full user+assistant exchange is stored as one coherent episode + speaker window without double-writing raw turns.
            return;
        }

        // Shared DM / Room: index into the host brain AND each seated participant's own BrainId,
        // preserving strict trust (IsOwner == true ONLY when authorAccount owns that target brain).
        foreach (var (targetBrain, ownerAccount) in EnumerateParticipantBrains())
        {
            var isTargetOwner = string.Equals(authorAccount, ownerAccount, StringComparison.OrdinalIgnoreCase)
                || string.Equals(authorAccount, targetBrain.Value, StringComparison.OrdinalIgnoreCase);
            await SafeRecordTurnChunkAsync(
                targetBrain,
                MemorySourceKind.FriendChat,
                MemoryTrustLevel.SharedParticipant,
                title,
                new MemoryTurnChunkInput(said.Id.Value, authorAccount, authorAccount, IsOwner: isTargetOwner, said.Text, said.At),
                participants);
        }
    }

    private async Task IndexSharedAssistantReplyMemoryAsync(string replyId, string agentHandle, string replyText)
    {
        if (string.IsNullOrWhiteSpace(replyText) || Context.ClassOf("ai.personal-memory") is null) { return; }
        var title = !string.IsNullOrWhiteSpace(State.Title) ? State.Title! : "Shared Conversation";
        var now = Clock.GetUtcNow();
        var participants = ResolveThreadParticipantNames(agentHandle);
        foreach (var (targetBrain, _) in EnumerateParticipantBrains())
        {
            await SafeRecordTurnChunkAsync(
                targetBrain,
                MemorySourceKind.FriendChat,
                MemoryTrustLevel.SharedParticipant,
                title,
                new MemoryTurnChunkInput($"reply-{replyId}", agentHandle, agentHandle, IsOwner: false, replyText, now),
                participants);
        }
    }

    private IEnumerable<(BrainId Brain, string Account)> EnumerateParticipantBrains(string[]? extraParticipantIds = null)
    {
        var yielded = new HashSet<string>(StringComparer.Ordinal) { Id.Brain.Value };
        yield return (Id.Brain, Id.Brain.Value);

        foreach (var member in State.Members)
        {
            if (!string.IsNullOrWhiteSpace(member.Brain.Value) && yielded.Add(member.Brain.Value))
            {
                yield return (member.Brain, member.Account);
            }
        }

        if (extraParticipantIds is not { Length: > 0 }) { yield break; }
        var defaultAgent = Sup.DefaultAgentId;
        foreach (var raw in extraParticipantIds)
        {
            if (!string.IsNullOrWhiteSpace(raw)
                && !raw.StartsWith("agent-", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(raw, "You", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(raw, defaultAgent, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(raw, "Assistant", StringComparison.OrdinalIgnoreCase)
                && BrainId.IsValid(raw.Trim())
                && yielded.Add(raw.Trim()))
            {
                yield return (new BrainId(raw.Trim()), raw.Trim());
            }
        }
    }

    private string[] ResolveThreadParticipantNames(string currentSpeaker)
        => [.. new[] { Id.Brain.Value, currentSpeaker }
            .Concat(State.Members.Select(static m => m.Account))
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    private async Task SafeRecordTurnChunkAsync(
        BrainId targetBrain,
        MemorySourceKind kind,
        MemoryTrustLevel trust,
        string title,
        MemoryTurnChunkInput chunk,
        string[] participants)
    {
        try
        {
            if (Sup.PersonalMemory(targetBrain) is not { } personalMemory) { return; }
            using var _ = Sup.ModuleOf(targetBrain);
            await personalMemory
                .RecordTurnChunk(ConvId.Value, kind, trust, title, chunk, participants);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Turn chunk memory indexing skipped for brain {BrainId}.", targetBrain.Value);
        }
    }

    private async Task CommitAsync(ConversationState next, bool announce, string? activityText = null)
    {
        using var _ = Sup.OwnModuleIfForeign();
        var committed = next with
        {
            SchemaVersion = next.SchemaVersion < CurrentStateSchemaVersion
                ? CurrentStateSchemaVersion
                : next.SchemaVersion,
            Revision = announce ? State.Revision + 1 : State.Revision,
        };
        committed = await ConversationCasPageStore.SealOverflowIfNeededAsync(committed, Id.Brain, Sup.CasStore);
        await Store(committed);
        if (!announce) { return; }
        string? latest = committed.ActiveRun is null && ConversationSupport.LatestPreview(committed) is var line && !string.Equals(line, _announcedLine ?? "", StringComparison.Ordinal) ? (_announcedLine = line) : null;
        try { await Publish(new ConversationChanged(ConvId, committed.Revision) { ActivityText = activityText is null ? null : ConversationSupport.ClipActivity(activityText), LatestLine = latest }); }
        catch (Exception error) { _logger.LogWarning(error, "ConversationChanged signal delivery failed."); }
    }

    private string RequireSameBrainOwner() { RequireSameBrain(); return CallerAccount().Value; }
}
