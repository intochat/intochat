using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Compute;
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
using ContractState = IntoChat.OS.Modules.Flutter.Conversations.ConversationState;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed class ConversationTurnOrchestrator(ConversationNeuron grain)
{
    private const int MaxSayCharacters = 32_000;
    private const int MaxTrackedStartedReplies = 256;
    private const string WatchdogTimerName = "conversation.watchdog";
    private const string ResponderTimeoutTimerName = "conversation.responder.timeout";
    private static readonly TimeSpan WatchdogDelay = TimeSpan.FromSeconds(2);

    private readonly HashSet<string> _startedReplies = new(StringComparer.Ordinal);
    private readonly Queue<string> _startedRepliesOrder = new();
    private PendingWatchdog? _pendingWatchdog;
    private ParkedResponder? _parkedResponder;

    private sealed record PendingWatchdog(EntryId EntryId, string? RunId, string Text, string? ModelId, string Author);
    private sealed record ParkedResponder(string RunId, string AgentId, string DisplayName, string Responder, SenderIdentity Sender, bool IsShared);

    private ConversationState State => grain.StateValue;
    private ConversationSupport Sup => grain.Sup;

    public async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        if (State.SchemaVersion < ConversationNeuron.CurrentStateSchemaVersion)
        {
            var previousVersion = State.SchemaVersion;
            var migrated = ConversationNeuron.MigrateState(State);
            grain.Logger.LogInformation(
                "Migrating ConversationNeuron {ConversationKey} persisted state from schema v{PreviousVersion} to v{CurrentVersion}.",
                grain.NeuronIdValue.FullKey(), previousVersion, ConversationNeuron.CurrentStateSchemaVersion);
            await grain.StoreStateAsync(migrated);
        }
        if (State.Members.Length > 0) { await grain.NeuronContextValue.Wires.Ensure<FriendRemoved>(FriendsDefaults.Id(grain.NeuronIdValue.Brain.Value)); }
        await Sup.SyncPersistedOffersAsync(State, cancellationToken);
        if (State.ActiveRun is { } open)
        {
            var closed = open with { Status = AgentRunStatus.Interrupted, EndedAt = grain.Clock.GetUtcNow(), Error = "Activation ended before reply completed." };
            await grain.CommitStateAsync(State with { ActiveRun = null, Replacing = null, Runs = ConversationSupport.KeepRun(State.Runs, closed) }, announce: true);
        }
    }

    public async Task OnDeactivateAsync()
    {
        CancelWatchdog();
        _parkedResponder = null;
        grain.NeuronContextValue.Timers.Stop(ResponderTimeoutTimerName);
        if (State.ActiveRun is { } open
            && grain.Replies.TryGetValue(open.RunId, out var buf)
            && buf.Visible.Length > (open.Reply?.Length ?? 0))
        {
            await grain.StoreStateAsync(State with { ActiveRun = open with { Reply = buf.Visible } });
        }
    }

    public async Task OnReminderAsync(string name)
    {
        if (string.Equals(name, ResponderTimeoutTimerName, StringComparison.Ordinal))
        {
            await HandleResponderTimeoutAsync();
            return;
        }
        if (!string.Equals(name, WatchdogTimerName, StringComparison.Ordinal)) { return; }
        var pending = _pendingWatchdog;
        CancelWatchdog();
        if (pending is null || HasReplyStarted(pending.EntryId, pending.RunId)) { return; }
        DispatchWatchdog(pending);
    }

    private void DispatchWatchdog(PendingWatchdog pending)
    {
        var conversationKey = grain.NeuronIdValue.FullKey();
        var agentId = !string.IsNullOrWhiteSpace(State.LeadAgentId)
            ? State.LeadAgentId.Trim().TrimStart('@')
            : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
        grain.Logger.LogWarning(
            "2s Safe-Mode Watchdog triggered for conversation {ConversationKey}, entry {EntryId}: no BeginReply observed; invoking IAgentTurnEngine directly.",
            conversationKey, pending.EntryId.Value);

        using var moduleScope = Sup.OwnModuleIfForeign();
        var dispatch = grain.BrainValue.Get<IAgentTurnEngine>().TriggerWatchdogTurnAsync(
            new AgentTurnRequest(agentId, conversationKey, pending.Text, pending.EntryId.Value, IsWatchdogFallback: true, ModelId: pending.ModelId, OriginPersonAccount: pending.Author));
        _ = dispatch.ContinueWith(
            t => grain.Logger.LogWarning(t.Exception?.GetBaseException(), "2s Safe-Mode Watchdog fallback failed for {ConversationKey}.", conversationKey),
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
            grain.NeuronContextValue.Timers.Stop(ResponderTimeoutTimerName);
            return;
        }

        await grain.WriteGate.WaitAsync(CancellationToken.None);
        try
        {
            var open = State.ActiveRun is { } active && string.Equals(active.RunId, parked.RunId, StringComparison.Ordinal) ? active : null;
            if (open is null) { return; }
            var now = grain.Clock.GetUtcNow();
            var agentParticipant = new Participant.Assistant(parked.AgentId);
            var closedRun = open with { Status = AgentRunStatus.Failed, EndedAt = now, Error = $"{parked.DisplayName} did not reply in time.", Failure = AgentFailure.TimedOut };
            var notice = new Said(EntryIds.Reply(parked.RunId), agentParticipant, now, $"{parked.DisplayName} did not reply in time.", Sender: parked.Sender);
            var next = State with
            {
                PostureLocked = true,
                Participants = ConversationSupport.WithParticipants(State.Participants, agentParticipant),
                Log = ConversationLog.Append(State.Log, State.Revision + 1, notice),
                ActiveRun = null,
                Replacing = null,
                Runs = ConversationSupport.KeepRun(State.Runs, closedRun),
            };
            await grain.CommitStateAsync(next, announce: true);
        }
        finally
        {
            grain.WriteGate.Release();
            grain.NeuronContextValue.Timers.Stop(ResponderTimeoutTimerName);
        }
        if (parked.IsShared) { await Sup.NudgeDirectoriesAsync(State); }
    }

    public async Task<ContractState> GetStateAsync(CancellationToken ct)
    {
        if (!grain.IsSameBrain()) { await Sup.RequireSeat(State, requireEditor: false); }
        else if (await Sup.TryImportLegacyAsync(State, grain.CallerAccountId()) is { } imported)
        {
            await grain.WriteGate.WaitAsync(ct);
            try { await grain.CommitStateAsync(imported.NextState, announce: imported.Announce); }
            finally { grain.WriteGate.Release(); }
        }
        var blocked = State.Blocked || (grain.IsSameBrain() && await Sup.ActiveInterruptReasonAsync(State) is not null);
        var combinedLog = await ConversationCasPageStore.LoadCombinedLogAsync(State, grain.NeuronIdValue.Brain, Sup.CasStore, ct: ct);
        return Sup.ToContractState(State, grain.ConvId, grain.Presence, grain.Replies, combinedLog) with { Blocked = blocked };
    }

    public async Task<ConversationEntry> PostUserMessageCoreAsync(string text, ModelId? model, AttachmentRef[]? attachments, string? clientMessageId, EntryId? replyTo, CancellationToken ct)
    {
        var isShared = State.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        var author = isShared ? await Sup.RequireSeat(State, requireEditor: true) : grain.RequireSameBrainOwner();
        if (!isShared && await Sup.TryImportLegacyAsync(State, grain.CallerAccountId()) is { } imported)
        {
            await grain.WriteGate.WaitAsync(ct);
            try { await grain.CommitStateAsync(imported.NextState, announce: imported.Announce); }
            finally { grain.WriteGate.Release(); }
        }

        var callerBrain = grain.IsSameBrain() ? grain.NeuronIdValue.Brain : grain.RequireCallerIdentity().Brain;
        var prep = await Sup.PrepareUserMessageAsync(State, grain.ConvId, author, grain.IsSameBrain(), callerBrain, text, attachments, clientMessageId, replyTo, MaxSayCharacters, model);
        if (prep.NextState is null) { return prep.Entry; }
        UserMessagePosted signal;
        await grain.WriteGate.WaitAsync(ct);
        try
        {
            var said = (Said)prep.Entry;
            if (said.MessageId is { } mid && ConversationLog.SaidWithMessageId(State.Log, mid, said.By) is { } raced) { return raced; }
            var next = State with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(State.Participants, said.By), Log = ConversationLog.Append(State.Log, State.Revision + 1, said), HandoffLimitNotice = null };
            await grain.CommitStateAsync(next, announce: true, activityText: prep.Activity);
            signal = prep.Signal! with { Revision = State.Revision };
        }
        finally { grain.WriteGate.Release(); }
        await grain.PublishSignalAsync(signal);
        await IndexHumanTurnMemoryAsync(prep.Entry, author, isShared);
        if (isShared)
        {
            await Sup.NudgeDirectoriesAsync(State);
            if (!string.IsNullOrWhiteSpace(signal.TargetAgentHandle))
            {
                if (FindResponderSeat(signal.TargetAgentHandle, isShared: true) is { } sharedResponder) { await ParkResponderRunAsync(signal, sharedResponder, isShared: true, ct); }
                else { RouteOrScheduleWatchdog(signal, isSharedRoomMention: true); }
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
        if (grain.Services?.GetService<IConversationTurnRouter>() is { } router)
        {
            using var moduleScope = Sup.OwnModuleIfForeign();
            router.DispatchTurn(grain.BrainValue, grain.NeuronIdValue.FullKey(), State.LeadAgentId, State.Agents.FirstOrDefault()?.AgentId, signal, Sup.DefaultAgentId, isSharedRoomMention);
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
        if (isShared) { return null; }
        var leadId = !string.IsNullOrWhiteSpace(State.LeadAgentId) ? State.LeadAgentId.Trim().TrimStart('@') : null;
        var primary = (leadId is not null ? State.Agents.FirstOrDefault(a => string.Equals(a.AgentId, leadId, StringComparison.OrdinalIgnoreCase)) : null) ?? State.Agents.FirstOrDefault();
        return primary is { Definition.Responder.Length: > 0 } ? primary : null;
    }

    private async Task ParkResponderRunAsync(UserMessagePosted signal, SeatedAgent seated, bool isShared, CancellationToken ct)
    {
        var responder = seated.Definition.Responder!;
        var runId = EntryIds.RunOf(signal.EntryId) ?? Guid.NewGuid().ToString("N");
        var displayName = string.IsNullOrWhiteSpace(seated.Definition.DisplayName) ? seated.AgentId : seated.Definition.DisplayName;
        var sender = new SenderIdentity(seated.AgentId, displayName, SenderKind.Agent, RoomScoped: isShared);
        var activeRun = new AgentRun(runId, AgentRunStatus.Running, signal.Text, grain.Clock.GetUtcNow()) { TraceId = TraceContext.Current?.TraceId };

        await grain.WriteGate.WaitAsync(ct);
        try
        {
            CancelWatchdog();
            _parkedResponder = new ParkedResponder(runId, seated.AgentId, displayName, responder, sender, isShared);
            await grain.CommitStateAsync(State with { PostureLocked = true, ActiveRun = activeRun }, announce: true);
        }
        finally { grain.WriteGate.Release(); }

        grain.NeuronContextValue.Timers.Start(ResponderTimeoutTimerName, seated.Definition.Timeout, period: null);
        try
        {
            using var _ = Sup.OwnModuleIfForeign();
            await grain.PublishSignalAsync(new ReplyRequested(grain.ConvId, signal.EntryId, signal.Text, runId, seated.AgentId));
        }
        catch (Exception error)
        {
            grain.Logger.LogWarning(error, "ReplyRequested signal delivery failed for entry {Entry}.", signal.EntryId.Value);
        }
    }

    private void ScheduleDefaultAgentWatchdog(UserMessagePosted signal, bool isSharedRoomMention = false)
    {
        if (signal.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal) || signal.EntryId.Value.StartsWith("voice/", StringComparison.Ordinal)) { return; }
        if (!isSharedRoomMention
            && signal.Attachments is { Length: > 0 } atts
            && atts.All(static a => Attachments.AttachmentValidator.IsSqliteMediaType(a.MediaType))
            && (string.IsNullOrWhiteSpace(signal.Text) || signal.Text.Contains("import", StringComparison.OrdinalIgnoreCase)))
        { return; }
        if (!isSharedRoomMention && State.Agents.Length > 0 && State.Agents.All(static a => !string.IsNullOrWhiteSpace(a.Definition.Responder))) { return; }

        var defaultAgent = !string.IsNullOrWhiteSpace(State.LeadAgentId) ? State.LeadAgentId.Trim().TrimStart('@') : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
        var target = signal.TargetAgentHandle?.Trim().TrimStart('@');
        if (!isSharedRoomMention && !string.IsNullOrWhiteSpace(target) && !string.Equals(target, defaultAgent, StringComparison.OrdinalIgnoreCase)) { return; }

        CancelWatchdog();
        _pendingWatchdog = new PendingWatchdog(signal.EntryId, EntryIds.RunOf(signal.EntryId), signal.Text, signal.ModelId, signal.AuthorAccount);
        grain.NeuronContextValue.Timers.Start(WatchdogTimerName, WatchdogDelay, period: null, keepAlive: true);
    }

    public Task CheckWatchdogAsync(EntryId entryId)
    {
        grain.RequireSameBrainAccess();
        if (_pendingWatchdog is { } pending && pending.EntryId == entryId)
        {
            CancelWatchdog();
            if (!HasReplyStarted(pending.EntryId, pending.RunId)) { DispatchWatchdog(pending); }
        }
        return Task.CompletedTask;
    }

    private void TrackStartedReply(string id)
    {
        if (_startedReplies.Add(id))
        {
            _startedRepliesOrder.Enqueue(id);
            while (_startedRepliesOrder.Count > MaxTrackedStartedReplies) { _startedReplies.Remove(_startedRepliesOrder.Dequeue()); }
        }
    }

    private void CancelWatchdog()
    {
        _pendingWatchdog = null;
        grain.NeuronContextValue.Timers.Stop(WatchdogTimerName);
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

    public async Task<ReplyHandle> BeginReplyAsync(string agentHandle, string? inReplyToId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        grain.RequireSameBrainAccess();
        var cleanHandle = agentHandle.Trim();
        var replyId = !string.IsNullOrWhiteSpace(inReplyToId) && EntryIds.RunOf(new EntryId(inReplyToId.Trim())) is { } parsed ? parsed : Guid.NewGuid().ToString("N");
        var entryId = EntryIds.Reply(replyId);
        await grain.WriteGate.WaitAsync(ct);
        try
        {
            CancelWatchdog();
            var (nextState, startedHandle, preCancelled) = AgentRunLifecycle.Begin(State, replyId, entryId, cleanHandle, grain.Clock.GetUtcNow(), TraceContext.Current?.TraceId);
            if (preCancelled) { return startedHandle; }
            TrackStartedReply(replyId);
            if (!string.IsNullOrWhiteSpace(inReplyToId)) { TrackStartedReply(inReplyToId.Trim()); }
            grain.Replies[replyId] = new ConversationSupport.ReplyBuffer(cleanHandle, entryId);
            await grain.CommitStateAsync(nextState, announce: true);
            return new ReplyHandle(replyId, entryId, cleanHandle, State.Revision);
        }
        finally { grain.WriteGate.Release(); }
    }

    public async Task<TurnSlice> BeginTurnSliceAsync(string agentHandle, string? inReplyToId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        grain.RequireSameBrainAccess();

        if (State.TrustPosture != ThreadTrustPosture.CrossBrainShared && await Sup.TryImportLegacyAsync(State, grain.CallerAccountId()) is { } imported)
        {
            await grain.WriteGate.WaitAsync(ct);
            try { await grain.CommitStateAsync(imported.NextState, announce: imported.Announce); }
            finally { grain.WriteGate.Release(); }
        }

        var cleanHandle = agentHandle.Trim();
        var token = cleanHandle.TrimStart('@');
        var replyId = !string.IsNullOrWhiteSpace(inReplyToId) && EntryIds.RunOf(new EntryId(inReplyToId.Trim())) is { } parsed ? parsed : Guid.NewGuid().ToString("N");
        var entryId = EntryIds.Reply(replyId);

        await grain.WriteGate.WaitAsync(ct);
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
                return new TurnSlice(new ReplyHandle(replyId, entryId, cleanHandle, priorRevision), priorRevision, State.TrustPosture, State.Title, seated, currentSaid, LatestSummary: null, SummaryUpTo: null, PostSummaryEntries: [], AlreadyAnswered: true);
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
                if (entry is Summarized) { continue; }
                if (!string.IsNullOrWhiteSpace(inReplyToId) && string.Equals(entry.Id.Value, inReplyToId.Trim(), StringComparison.Ordinal)) { continue; }
                postSummary.Add(entry);
            }

            var (nextState, startedHandle, preCancelled) = AgentRunLifecycle.Begin(State, replyId, entryId, cleanHandle, grain.Clock.GetUtcNow(), TraceContext.Current?.TraceId);
            if (preCancelled)
            {
                return new TurnSlice(startedHandle, priorRevision, State.TrustPosture, State.Title, seated, currentSaid, latestSummary, summaryUpTo, [.. postSummary]);
            }

            TrackStartedReply(replyId);
            if (!string.IsNullOrWhiteSpace(inReplyToId)) { TrackStartedReply(inReplyToId.Trim()); }
            grain.Replies[replyId] = new ConversationSupport.ReplyBuffer(cleanHandle, entryId);
            await grain.CommitStateAsync(nextState, announce: true);
            return new TurnSlice(new ReplyHandle(replyId, entryId, cleanHandle, State.Revision), priorRevision, State.TrustPosture, State.Title, seated, currentSaid, latestSummary, summaryUpTo, [.. postSummary]);
        }
        finally { grain.WriteGate.Release(); }
    }

    public async Task AppendCompactionCheckpointAsync(string agentHandle, EntryId upTo, string summaryMarkdown, CancellationToken ct)
    {
        grain.RequireSameBrainAccess();
        if (string.IsNullOrWhiteSpace(summaryMarkdown) || string.IsNullOrWhiteSpace(upTo.Value)) { return; }
        var cleanAgent = string.IsNullOrWhiteSpace(agentHandle) ? Sup.DefaultAgentId : agentHandle.Trim().TrimStart('@');
        var maskedSummary = await Sup.Mask(summaryMarkdown.Trim());
        if (string.IsNullOrWhiteSpace(maskedSummary)) { return; }

        await grain.WriteGate.WaitAsync(ct);
        try
        {
            if (!State.Log.Any(item => item.Entry.Id == upTo)) { return; }
            var lastSummaryIndex = ConversationLog.LastSummaryIndex(State.Log);
            if (lastSummaryIndex >= 0 && State.Log[lastSummaryIndex].Entry is Summarized existing && existing.UpTo == upTo) { return; }
            var summaryEntry = new Summarized(EntryIds.Summary(Guid.NewGuid().ToString("N")), new Participant.Assistant(cleanAgent), grain.Clock.GetUtcNow(), maskedSummary, upTo);
            await grain.CommitStateAsync(State with { Log = ConversationLog.Append(State.Log, State.Revision + 1, summaryEntry) }, announce: false);
        }
        finally { grain.WriteGate.Release(); }
    }

    public async Task StreamDeltaAsync(string replyId, string textDelta, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        grain.RequireSameBrainAccess();
        if (string.IsNullOrEmpty(textDelta) || AgentRunLifecycle.IsTombstoned(State, replyId)) { return; }
        var buf = grain.Replies.TryGetValue(replyId, out var found) ? found : (grain.Replies[replyId] = new ConversationSupport.ReplyBuffer(Sup.DefaultAgentId, EntryIds.Reply(replyId)));
        var holdback = buf.Holdback ??= await Sup.TailLength();
        var at = buf.StreamedLength;
        var delta = await buf.AppendAndMaskSafeDeltaAsync(textDelta, holdback, Sup.Mask);
        if (delta.Length == 0 || AgentRunLifecycle.IsTombstoned(State, replyId)) { return; }
        await grain.PublishEphemeralSignalAsync(new TextDelta(grain.ConvId, buf.EntryId, delta) { At = at });
    }

    public async Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards, string? singleTool, CancellationToken ct, string? modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        grain.RequireSameBrainAccess();
        grain.Replies.Remove(replyId, out var buf);
        if (AgentRunLifecycle.IsTombstoned(State, replyId)) { return; }
        string masked;
        if (buf is not null)
        {
            var at = buf.StreamedLength;
            var (fullMasked, tail) = await buf.FlushAsync(Sup.Mask);
            masked = fullMasked;
            if (tail.Length > 0 && !AgentRunLifecycle.IsTombstoned(State, replyId))
            {
                await grain.PublishEphemeralSignalAsync(new TextDelta(grain.ConvId, buf.EntryId, tail) { At = at });
            }
        }
        else
        {
            masked = await Sup.Mask(State.ActiveRun?.Reply ?? string.Empty);
        }
        ModelId? model = !string.IsNullOrWhiteSpace(modelId) ? new ModelId(modelId.Trim()) : null;
        await CommitAssistantReplyAsync(replyId, buf?.EntryId ?? EntryIds.Reply(replyId), buf?.AgentHandle ?? Sup.DefaultAgentId, masked, model, Visibility.Everyone, cards, State.Replacing, singleTool, ct, requireOpenOrFreshRun: true);
    }

    public async Task AttachGiReceiptAsync(string replyId, GiTurnReceipt receipt, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ArgumentNullException.ThrowIfNull(receipt);
        grain.RequireSameBrainAccess();
        var cleanId = replyId.Trim();
        var replyEntryId = EntryIds.Reply(cleanId);

        await grain.WriteGate.WaitAsync(ct);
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
                else { newLog[i] = item; }
            }
            if (updated) { await grain.CommitStateAsync(State with { Log = newLog }, announce: true); return; }
            if (grain.Replies.ContainsKey(cleanId) || (State.ActiveRun is { } active && string.Equals(active.RunId, cleanId, StringComparison.Ordinal)))
            {
                grain.PendingGiReceipts[cleanId] = receipt;
            }
        }
        finally { grain.WriteGate.Release(); }
    }

    public async Task FailReplyAsync(string replyId, string error, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        grain.RequireSameBrainAccess();
        grain.Replies.Remove(replyId);
        await grain.WriteGate.WaitAsync(ct);
        try
        {
            var (next, applied) = AgentRunLifecycle.TryFail(State, replyId, error, grain.Clock.GetUtcNow());
            if (applied) { await grain.CommitStateAsync(next, announce: true); }
        }
        finally { grain.WriteGate.Release(); }
    }

    public async Task RecordToolCallAsync(string replyId, string callId, string toolName, string argumentsJson, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        grain.RequireSameBrainAccess();
        await grain.WriteGate.WaitAsync(ct);
        try
        {
            var hasBuf = grain.Replies.TryGetValue(replyId, out var buf);
            var agent = new Participant.Assistant(hasBuf ? buf!.AgentHandle : Sup.DefaultAgentId);
            var maskedArgs = await Sup.Mask(argumentsJson ?? "{}");
            var entry = new Called(EntryIds.Call(replyId, callId), agent, grain.Clock.GetUtcNow(), toolName, maskedArgs);
            var activeRun = State.ActiveRun is { } open && string.Equals(open.RunId, replyId, StringComparison.Ordinal) && buf is not null && buf.Visible.Length > (open.Reply?.Length ?? 0)
                ? open with { Reply = buf.Visible }
                : State.ActiveRun;
            await grain.CommitStateAsync(State with { ActiveRun = activeRun, Log = ConversationLog.Append(State.Log, State.Revision + 1, entry) }, announce: true);
        }
        finally { grain.WriteGate.Release(); }
    }

    public async Task RecordToolResultAsync(string replyId, string callId, string toolName, string resultJson, bool ok, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        grain.RequireSameBrainAccess();
        await grain.WriteGate.WaitAsync(ct);
        try
        {
            var hasBuf = grain.Replies.TryGetValue(replyId, out var buf);
            buf?.Holdback = null;
            var agent = new Participant.Assistant(hasBuf ? buf!.AgentHandle : Sup.DefaultAgentId);
            var maskedResult = await Sup.Mask(resultJson ?? "{}");
            var entry = new Returned(EntryIds.Result(replyId, callId), agent, grain.Clock.GetUtcNow(), toolName, maskedResult, ok, null);
            await grain.CommitStateAsync(State with { Log = ConversationLog.Append(State.Log, State.Revision + 1, entry) }, announce: true);
        }
        finally { grain.WriteGate.Release(); }
    }

    public async Task<ConversationEntry> PostReplyAsync(string agentHandle, string text, UiCardPayload[]? cards, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        if (string.IsNullOrWhiteSpace(text) && cards is not { Length: > 0 }) { throw new ArgumentException("Reply requires text or cards.", nameof(text)); }
        grain.RequireSameBrainAccess();
        var replyId = Guid.NewGuid().ToString("N");
        return await CommitAssistantReplyAsync(replyId, EntryIds.Reply(replyId), agentHandle.Trim(), await Sup.Mask(text ?? string.Empty), model: null, Visibility.Everyone, cards, replaces: null, singleTool: null, ct);
    }

    public async Task PostAsync(string text, string id, Visibility visibility, string? runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        grain.RequireSameBrainAccess();
        var entryId = EntryIds.Post(id);
        if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }

        if (!string.IsNullOrWhiteSpace(runId))
        {
            var trimmedRunId = runId.Trim();
            var parked = _parkedResponder;
            if (parked is null || !string.Equals(parked.RunId, trimmedRunId, StringComparison.Ordinal))
            {
                if (State.Runs.Any(r => string.Equals(r.RunId, trimmedRunId, StringComparison.Ordinal))) { return; }
                throw new UnauthorizedAccessException("Only the seated responder for a parked run may reply to it.");
            }
            if (grain.RequireCallerIdentity().Actor is not Actor.App app || !string.Equals(app.Key, parked.Responder, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException($"Caller is not authorized to reply for responder seat '{parked.AgentId}'.");
            }
            _parkedResponder = null;
            grain.NeuronContextValue.Timers.Stop(ResponderTimeoutTimerName);
            await CommitAssistantReplyAsync(parked.RunId, entryId, parked.AgentId, await Sup.Mask(text), model: null, visibility, cards: null, replaces: null, singleTool: null, CancellationToken.None);
            return;
        }

        if (State.ActiveRun is not null) { throw new InvalidOperationException("The conversation is answering; post again when the run ends."); }
        await CommitAssistantReplyAsync("post/" + id, entryId, State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId, await Sup.Mask(text), model: null, visibility, cards: null, replaces: null, singleTool: null, CancellationToken.None);
    }

    public async Task PostCallSummaryAsync(CallSummaryDto summary, string id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        grain.RequireSameBrainAccess();

        var entryId = EntryIds.Post(id.Trim());
        var modeLabel = string.Equals(summary.Mode, "video", StringComparison.OrdinalIgnoreCase) ? "Video call" : "Voice call";
        var duration = TimeSpan.FromSeconds(Math.Max(1, summary.DurationSeconds));
        var minutes = (int)duration.TotalMinutes;
        var length = minutes > 0 ? $"{minutes} min {duration.Seconds:00} s" : $"{Math.Max(1, duration.Seconds)} s";
        var fallbackText = $"{modeLabel} · {length}";
        var agentId = State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId;
        var senderName = State.Agents.FirstOrDefault()?.Definition.DisplayName ?? agentId;

        await grain.WriteGate.WaitAsync(ct);
        try
        {
            if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }
            var assistant = new Participant.Assistant(agentId);
            var said = new Said(entryId, assistant, summary.EndedAt != default ? summary.EndedAt : grain.Clock.GetUtcNow(), fallbackText, Sender: new SenderIdentity(agentId, senderName, SenderKind.Agent), Visible: Visibility.Everyone, CallSummary: summary);
            await grain.CommitStateAsync(State with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(State.Participants, assistant), Log = ConversationLog.Append(State.Log, State.Revision + 1, said) }, announce: true, activityText: fallbackText);
        }
        finally { grain.WriteGate.Release(); }
    }

    public async Task VoicedAsync(string heard, string reply, ModelId model, string id)
    {
        if (grain.NeuronContextValue.Caller is { Actor: not Actor.Person })
        { throw new RuleViolationException(new Rejected("voiced", ["person-only"], ["Only a person participating in the conversation may record a voice exchange."])); }
        grain.RequireSameBrainAccess();
        if (State.ActiveRun is not null) { throw new InvalidOperationException("The conversation is answering; wait until the active run completes."); }
        (ConversationState NextState, UserMessagePosted UserSignal, AssistantReplyPosted ReplySignal, string Activity)? voiced;
        await grain.WriteGate.WaitAsync();
        try
        {
            voiced = await Sup.PrepareVoicedAsync(State, grain.ConvId, grain.CallerAccountId(), heard, reply, model, id);
            if (voiced is null) { return; }
            await grain.CommitStateAsync(voiced.Value.NextState, announce: true, activityText: voiced.Value.Activity);
        }
        finally { grain.WriteGate.Release(); }
        await grain.PublishSignalAsync(voiced.Value.UserSignal);
        await grain.PublishSignalAsync(voiced.Value.ReplySignal);
    }

    public async Task StopAsync()
    {
        grain.RequireSameBrainAccess();
        string? cancelledRunId = null;
        await grain.WriteGate.WaitAsync();
        try
        {
            var pendingRunId = _pendingWatchdog?.RunId;
            CancelWatchdog();
            _parkedResponder = null;
            grain.NeuronContextValue.Timers.Stop(ResponderTimeoutTimerName);
            string? partialReply = State.ActiveRun?.Reply;
            if (State.ActiveRun is { } open && grain.Replies.Remove(open.RunId, out var buf) && buf.Raw.Length > 0)
            {
                partialReply = (await buf.FlushAsync(Sup.Mask)).FullMasked;
            }
            var (next, stoppedId, changed) = AgentRunLifecycle.Stop(State, pendingRunId, partialReply, grain.Clock.GetUtcNow());
            cancelledRunId = stoppedId;
            if (changed) { await grain.CommitStateAsync(next, announce: true); }
        }
        finally { grain.WriteGate.Release(); }
        if (cancelledRunId is not null)
        {
            try { await grain.BrainValue.Get<IAgentTurnEngine>().CancelTurnAsync(cancelledRunId); }
            catch (Exception error) { grain.Logger.LogDebug(error, "CancelTurnAsync failed for {RunId}.", cancelledRunId); }
        }
    }

    public async Task<string> RegenerateAsync(EntryId reply)
    {
        grain.RequireSameBrainAccess();
        var targetRunId = EntryIds.RunOf(reply);
        if (string.IsNullOrEmpty(targetRunId) || reply != EntryIds.Reply(targetRunId)) { throw new ArgumentException("Regenerate requires a reply entry id.", nameof(reply)); }
        await Sup.EnforceTrialTurnPolicyAsync();
        var newRunId = Guid.NewGuid().ToString("N");
        UserMessagePosted signal;
        await grain.WriteGate.WaitAsync();
        try
        {
            var latestRun = State.Runs.LastOrDefault(static r => !r.Posted);
            if (latestRun is null || !string.Equals(latestRun.RunId, targetRunId, StringComparison.Ordinal) || ConversationLog.IsSuperseded(State.Log, reply))
            { throw new InvalidOperationException("Only the latest run's reply can be regenerated."); }
            var promptEntry = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && s.By is Participant.Human);
            await grain.CommitStateAsync(State with { Replacing = reply }, announce: false);
            signal = new UserMessagePosted(grain.ConvId, EntryIds.Said(newRunId), promptEntry?.Text ?? latestRun.UserText, grain.CallerAccountId().Value, State.TrustPosture, State.Revision);
        }
        finally { grain.WriteGate.Release(); }
        await grain.PublishSignalAsync(signal);
        RouteOrScheduleWatchdog(signal);
        return newRunId;
    }

    public async Task CommitEntryMutationAsync(EntryId target, Func<Said, string, Said> transform)
    {
        var account = await Sup.RequireSeat(State, requireEditor: true);
        await grain.WriteGate.WaitAsync();
        try
        {
            var (mutated, _) = await ConversationCasPageStore.MutateEntryAcrossPagesAsync(State, grain.NeuronIdValue.Brain, Sup.CasStore, target, State.Revision + 1, said => transform(said, account));
            await grain.CommitStateAsync(mutated, announce: true);
        }
        finally { grain.WriteGate.Release(); }
        if (State.TrustPosture == ThreadTrustPosture.CrossBrainShared) { await Sup.NudgeDirectoriesAsync(State); }
    }

    private async Task<ConversationEntry> CommitAssistantReplyAsync(
        string replyId, EntryId entryId, string agentHandle, string maskedText, ModelId? model,
        Visibility visibility, UiCardPayload[]? cards, EntryId? replaces, string? singleTool,
        CancellationToken ct, bool requireOpenOrFreshRun = false)
    {
        ConversationEntry entry;
        AssistantReplyPosted? signal;
        string userText;
        ThreadTrustPosture posture;
        await grain.WriteGate.WaitAsync(ct);
        try
        {
            if (AgentRunLifecycle.IsTombstoned(State, replyId)
                || (requireOpenOrFreshRun && State.ActiveRun is { } active && !string.Equals(active.RunId, replyId, StringComparison.Ordinal))
                || (requireOpenOrFreshRun && State.ActiveRun is null))
            {
                return new Said(entryId, new Participant.Assistant(agentHandle), grain.Clock.GetUtcNow(), string.Empty);
            }

            userText = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && s.By is Participant.Human)?.Text ?? State.ActiveRun?.UserText ?? string.Empty;
            var (next, builtEntry, builtSignal) = Sup.PrepareAssistantReply(State, grain.ConvId, replyId, entryId, agentHandle, maskedText, model, visibility, cards, replaces);
            if (grain.PendingGiReceipts.Remove(replyId, out var pendingReceipt) && builtEntry is Said builtSaid)
            {
                var patchedSaid = builtSaid with { GiReceipt = pendingReceipt };
                var patchedLog = next.Log.ToArray();
                for (var i = patchedLog.Length - 1; i >= 0; i--)
                {
                    if (patchedLog[i].Entry.Id == builtSaid.Id) { patchedLog[i] = patchedLog[i] with { Entry = patchedSaid }; break; }
                }
                next = next with { Log = patchedLog };
                builtEntry = patchedSaid;
            }
            await grain.CommitStateAsync(next, announce: true);
            entry = builtEntry;
            signal = builtSignal;
            posture = State.TrustPosture;
        }
        finally { grain.WriteGate.Release(); }

        if (signal is not null) { await grain.PublishSignalAsync(signal); }
        if (posture != ThreadTrustPosture.CrossBrainShared && (!string.IsNullOrWhiteSpace(userText) || !string.IsNullOrWhiteSpace(maskedText)))
        {
            var normalizedAgent = string.IsNullOrWhiteSpace(agentHandle) ? Sup.DefaultAgentId : agentHandle.Trim().TrimStart('@');
            var settled = new TurnSettled(grain.ConvId.Value, replyId, normalizedAgent, TurnSettled.Clip(userText), TurnSettled.Clip(maskedText))
            {
                MemoryScopeKey = $"memory/bots/{normalizedAgent.ToLowerInvariant()}",
                SingleTool = string.IsNullOrWhiteSpace(singleTool) ? null : singleTool.Trim(),
            };
            await grain.PublishSignalAsync(settled);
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
        if (entry is not Said { Text.Length: > 0 } said || grain.NeuronContextValue.ClassOf("ai.personal-memory") is null || !isShared) { return; }
        var title = !string.IsNullOrWhiteSpace(State.Title) ? State.Title! : "Shared Conversation";
        var participants = ResolveThreadParticipantNames(authorAccount);
        foreach (var (targetBrain, ownerAccount) in EnumerateParticipantBrains())
        {
            var isTargetOwner = string.Equals(authorAccount, ownerAccount, StringComparison.OrdinalIgnoreCase)
                || string.Equals(authorAccount, targetBrain.Value, StringComparison.OrdinalIgnoreCase);
            await SafeRecordTurnChunkAsync(targetBrain, MemorySourceKind.FriendChat, MemoryTrustLevel.SharedParticipant, title,
                new MemoryTurnChunkInput(said.Id.Value, authorAccount, authorAccount, IsOwner: isTargetOwner, said.Text, said.At), participants);
        }
    }

    private async Task IndexSharedAssistantReplyMemoryAsync(string replyId, string agentHandle, string replyText)
    {
        if (string.IsNullOrWhiteSpace(replyText) || grain.NeuronContextValue.ClassOf("ai.personal-memory") is null) { return; }
        var title = !string.IsNullOrWhiteSpace(State.Title) ? State.Title! : "Shared Conversation";
        var now = grain.Clock.GetUtcNow();
        var participants = ResolveThreadParticipantNames(agentHandle);
        foreach (var (targetBrain, _) in EnumerateParticipantBrains())
        {
            await SafeRecordTurnChunkAsync(targetBrain, MemorySourceKind.FriendChat, MemoryTrustLevel.SharedParticipant, title,
                new MemoryTurnChunkInput($"reply-{replyId}", agentHandle, agentHandle, IsOwner: false, replyText, now), participants);
        }
    }

    private IEnumerable<(BrainId Brain, string Account)> EnumerateParticipantBrains()
    {
        var yielded = new HashSet<string>(StringComparer.Ordinal) { grain.NeuronIdValue.Brain.Value };
        yield return (grain.NeuronIdValue.Brain, grain.NeuronIdValue.Brain.Value);
        foreach (var member in State.Members)
        {
            if (!string.IsNullOrWhiteSpace(member.Brain.Value) && yielded.Add(member.Brain.Value))
            {
                yield return (member.Brain, member.Account);
            }
        }
    }

    private string[] ResolveThreadParticipantNames(string currentSpeaker)
        => [.. new[] { grain.NeuronIdValue.Brain.Value, currentSpeaker }
            .Concat(State.Members.Select(static m => m.Account))
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    private async Task SafeRecordTurnChunkAsync(BrainId targetBrain, MemorySourceKind kind, MemoryTrustLevel trust, string title, MemoryTurnChunkInput chunk, string[] participants)
    {
        try
        {
            if (Sup.PersonalMemory(targetBrain) is not { } personalMemory) { return; }
            using var _ = Sup.ModuleOf(targetBrain);
            await personalMemory.RecordTurnChunk(grain.ConvId.Value, kind, trust, title, chunk, participants);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            grain.Logger.LogDebug(ex, "Turn chunk memory indexing skipped for brain {BrainId}.", targetBrain.Value);
        }
    }
}
