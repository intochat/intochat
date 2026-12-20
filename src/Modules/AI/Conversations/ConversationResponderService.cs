using DigitalBrain.Capabilities.Compute;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed class ConversationResponderService(ConversationNeuron grain)
{
    private const int MaxTrackedStartedReplies = 256;
    private const string WatchdogTimerName = "conversation.watchdog";
    private const string ResponderTimeoutTimerName = "conversation.responder.timeout";
    private static readonly TimeSpan WatchdogDelay = TimeSpan.FromSeconds(2);

    private readonly SharedThreadMemoryIndexer _memoryIndexer = new(grain);
    private readonly HashSet<string> _startedReplies = new(StringComparer.Ordinal);
    private readonly Queue<string> _startedRepliesOrder = new();
    private PendingWatchdog? _pendingWatchdog;
    private ParkedResponder? _parkedResponder;

    internal sealed record PendingWatchdog(EntryId EntryId, string? RunId, string Text, string? ModelId, string Author);
    internal sealed record ParkedResponder(string RunId, string AgentId, string DisplayName, string Responder, SenderIdentity Sender, bool IsShared);

    private ConversationState State => grain.StateValue;
    private ConversationSupport Sup => grain.Sup;

    public ParkedResponder? CurrentParkedResponder => _parkedResponder;
    public string? PendingWatchdogRunId => _pendingWatchdog?.RunId;

    public async Task OnReminderAsync(string name)
    {
        if (string.Equals(name, ResponderTimeoutTimerName, StringComparison.Ordinal)) { await HandleResponderTimeoutAsync(); return; }
        if (!string.Equals(name, WatchdogTimerName, StringComparison.Ordinal)) { return; }

        var pending = _pendingWatchdog;
        CancelWatchdog();
        if (pending is not null && !HasReplyStarted(pending.EntryId, pending.RunId)) { DispatchWatchdog(pending); }
    }

    public async Task RouteOrScheduleWatchdogAsync(UserMessagePosted signal, bool isSharedRoomMention = false, CancellationToken ct = default)
    {
        if (grain.NeuronContextValue.ClassOf("behavior.host") is not null
            && await IsInoRouterMountedAndHealthyAsync(ct).ConfigureAwait(true))
        {
            ScheduleDefaultAgentWatchdog(signal, isSharedRoomMention);
            return;
        }

        if (grain.Services?.GetService<IConversationTurnRouter>() is { } router)
        {
            using var moduleScope = Sup.OwnModuleIfForeign();
            router.DispatchTurn(grain.BrainValue, grain.NeuronIdValue.FullKey(), State.LeadAgentId, State.Agents.FirstOrDefault()?.AgentId, signal, Sup.DefaultAgentId, isSharedRoomMention);
            return;
        }

        ScheduleDefaultAgentWatchdog(signal, isSharedRoomMention);
    }

    public SeatedAgent? FindResponderSeat(string? targetAgentHandle, bool isShared)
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

    public async Task ParkResponderRunAsync(UserMessagePosted signal, SeatedAgent seated, bool isShared, CancellationToken ct)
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
        await PublishReplyRequestedAsync(signal, runId, seated.AgentId);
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

    public void TrackStartedReply(string id)
    {
        if (_startedReplies.Add(id))
        {
            _startedRepliesOrder.Enqueue(id);
            while (_startedRepliesOrder.Count > MaxTrackedStartedReplies) { _startedReplies.Remove(_startedRepliesOrder.Dequeue()); }
        }
    }

    public void CancelWatchdog()
    {
        _pendingWatchdog = null;
        grain.NeuronContextValue.Timers.Stop(WatchdogTimerName);
    }

    public void ClearParkedResponder()
    {
        _parkedResponder = null;
        grain.NeuronContextValue.Timers.Stop(ResponderTimeoutTimerName);
    }

    public Task IndexHumanTurnMemoryAsync(ConversationEntry entry, string authorAccount, bool isShared)
        => _memoryIndexer.IndexHumanTurnMemoryAsync(entry, authorAccount, isShared);

    public Task IndexSharedAssistantReplyMemoryAsync(string replyId, string agentHandle, string replyText)
        => _memoryIndexer.IndexSharedAssistantReplyMemoryAsync(replyId, agentHandle, replyText);

    private void DispatchWatchdog(PendingWatchdog pending)
    {
        var conversationKey = grain.NeuronIdValue.FullKey();
        var agentId = !string.IsNullOrWhiteSpace(State.LeadAgentId) ? State.LeadAgentId.Trim().TrimStart('@') : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
        grain.Logger.LogWarning("2s Safe-Mode Watchdog triggered for conversation {ConversationKey}, entry {EntryId}: no BeginReply observed; invoking IAgentTurnEngine directly.", conversationKey, pending.EntryId.Value);
        using var moduleScope = Sup.OwnModuleIfForeign();
        var dispatch = grain.BrainValue.Get<IAgentTurnEngine>().TriggerWatchdogTurnAsync(
            new AgentTurnRequest(agentId, conversationKey, pending.Text, pending.EntryId.Value, IsWatchdogFallback: true, ModelId: pending.ModelId, OriginPersonAccount: pending.Author));
        _ = dispatch.ContinueWith(
            t => grain.Logger.LogWarning(t.Exception?.GetBaseException(), "2s Safe-Mode Watchdog fallback failed for {ConversationKey}.", conversationKey),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private async Task HandleResponderTimeoutAsync()
    {
        var parked = _parkedResponder;
        ClearParkedResponder();
        if (parked is null) { return; }

        await grain.WriteGate.WaitAsync(CancellationToken.None);
        try
        {
            if (State.ActiveRun is not { } open || !string.Equals(open.RunId, parked.RunId, StringComparison.Ordinal)) { return; }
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
        finally { grain.WriteGate.Release(); }
        if (parked.IsShared) { await Sup.Room.NudgeDirectoriesAsync(State); }
    }

    private async Task<bool> IsInoRouterMountedAndHealthyAsync(CancellationToken ct)
    {
        try
        {
            using var moduleScope = Sup.OwnModuleIfForeign();
            var host = grain.BrainValue.Get<IBehaviorHost>(new DigitalBrain.NeuronId(grain.NeuronIdValue.Brain, "behavior.host", IBehaviorHost.DefaultKey));
            var mounted = await host.ListMounted(ct).ConfigureAwait(true);
            var head = mounted.SelectMany(static m => m.Cursors).Select(static c => c.StreamHead).DefaultIfEmpty(0).Max();
            return Array.Exists(mounted, m =>
                string.Equals(m.ScriptId, "ino/ino-router", StringComparison.Ordinal)
                && m.Status is BehaviorMountStatus.Mounted or BehaviorMountStatus.Running
                && m.Cursors.All(c => head - c.CursorPosition <= 16));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return false; }
    }

    private bool ShouldDispatchDefaultWatchdog(UserMessagePosted signal, bool isSharedRoomMention)
    {
        if (signal.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal) || signal.EntryId.Value.StartsWith("voice/", StringComparison.Ordinal)) { return false; }
        if (!isSharedRoomMention && signal.Attachments is { Length: > 0 } atts && atts.All(static a => AttachmentValidator.IsSqliteMediaType(a.MediaType))
            && (string.IsNullOrWhiteSpace(signal.Text) || signal.Text.Contains("import", StringComparison.OrdinalIgnoreCase))) { return false; }
        if (!isSharedRoomMention && State.Agents.Length > 0 && State.Agents.All(static a => !string.IsNullOrWhiteSpace(a.Definition.Responder))) { return false; }

        var defaultAgent = !string.IsNullOrWhiteSpace(State.LeadAgentId) ? State.LeadAgentId.Trim().TrimStart('@') : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
        var target = signal.TargetAgentHandle?.Trim().TrimStart('@');
        return isSharedRoomMention || string.IsNullOrWhiteSpace(target) || string.Equals(target, defaultAgent, StringComparison.OrdinalIgnoreCase);
    }

    private void ScheduleDefaultAgentWatchdog(UserMessagePosted signal, bool isSharedRoomMention)
    {
        if (!ShouldDispatchDefaultWatchdog(signal, isSharedRoomMention)) { return; }

        CancelWatchdog();
        _pendingWatchdog = new PendingWatchdog(signal.EntryId, EntryIds.RunOf(signal.EntryId), signal.Text, signal.ModelId, signal.AuthorAccount);
        grain.NeuronContextValue.Timers.Start(WatchdogTimerName, WatchdogDelay, period: null, keepAlive: true);
    }

    private bool HasReplyStarted(EntryId entryId, string? runId)
        => _startedReplies.Contains(entryId.Value)
            || (!string.IsNullOrWhiteSpace(runId) && _startedReplies.Contains(runId))
            || (State.ActiveRun is { } active && !string.IsNullOrWhiteSpace(runId) && string.Equals(active.RunId, runId, StringComparison.Ordinal))
            || (!string.IsNullOrWhiteSpace(runId) && State.Log.Any(item => item.Entry.Id == EntryIds.Reply(runId)));

    private async Task PublishReplyRequestedAsync(UserMessagePosted signal, string runId, string agentId)
    {
        try
        {
            using var _ = Sup.OwnModuleIfForeign();
            await grain.PublishSignalAsync(new ReplyRequested(grain.ConvId, signal.EntryId, signal.Text, runId, agentId));
        }
        catch (Exception error) { grain.Logger.LogWarning(error, "ReplyRequested signal delivery failed for entry {Entry}.", signal.EntryId.Value); }
    }
}
