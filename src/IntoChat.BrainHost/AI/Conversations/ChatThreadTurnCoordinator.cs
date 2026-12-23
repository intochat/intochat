using IntoChat.Capabilities.Compute;
using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Conversations;

internal sealed class ChatThreadTurnCoordinator(ConversationNeuron grain)
{
    private const string ResponderTimeoutTimerName = "conversation.responder.timeout";
    private readonly SharedThreadMemoryIndexer _memoryIndexer = new(grain);
    private ParkedResponder? _parkedResponder;
    private string? _pendingRunId;

    internal sealed record ParkedResponder(
        string RunId,
        string AgentId,
        string DisplayName,
        string Responder,
        SenderIdentity Sender,
        bool IsShared);

    private ConversationState State => grain.StateValue;
    private ConversationSupport Sup => grain.Sup;

    public ParkedResponder? CurrentParkedResponder => _parkedResponder;
    public string? PendingRunId => _pendingRunId;

    public void SetPendingRun(string? runId) => _pendingRunId = runId;

    public void ClearPendingRun(string? runId = null)
    {
        if (runId is null || string.Equals(_pendingRunId, runId, StringComparison.Ordinal))
        {
            _pendingRunId = null;
        }
    }

    public void ClearParkedResponder()
    {
        _parkedResponder = null;
        grain.NeuronContextValue.Timers.Stop(ResponderTimeoutTimerName);
    }

    public Task OnReminderAsync(string name)
        => string.Equals(name, ResponderTimeoutTimerName, StringComparison.Ordinal)
            ? HandleResponderTimeoutAsync()
            : Task.CompletedTask;

    public Task IndexHumanTurnMemoryAsync(ConversationEntry entry, string authorAccount, bool isShared)
        => _memoryIndexer.IndexHumanTurnMemoryAsync(entry, authorAccount, isShared);

    public Task IndexSharedAssistantReplyMemoryAsync(string replyId, string agentHandle, string replyText)
        => _memoryIndexer.IndexSharedAssistantReplyMemoryAsync(replyId, agentHandle, replyText);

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

    public async Task ParkResponderRunAsync(UserMessagePosted signal, SeatedAgent seated, bool isShared)
    {
        var responder = seated.Definition.Responder!;
        var runId = EntryIds.RunOf(signal.EntryId) ?? Guid.NewGuid().ToString("N");
        var displayName = string.IsNullOrWhiteSpace(seated.Definition.DisplayName) ? seated.AgentId : seated.Definition.DisplayName;
        var sender = new SenderIdentity(seated.AgentId, displayName, SenderKind.Agent, RoomScoped: isShared);
        var activeRun = new AgentRun(runId, AgentRunStatus.Running, signal.Text, grain.Clock.GetUtcNow()) { TraceId = TraceContext.Current?.TraceId };

        _parkedResponder = new ParkedResponder(runId, seated.AgentId, displayName, responder, sender, isShared);
        await grain.CommitStateAsync(State with { PostureLocked = true, ActiveRun = activeRun }, announce: true);
        grain.NeuronContextValue.Timers.Start(ResponderTimeoutTimerName, seated.Definition.Timeout, period: null);
        await grain.PublishSignalAsync(new ReplyRequested(grain.ConvId, signal.EntryId, signal.Text, runId, seated.AgentId));
    }

    public async Task DispatchTurnIfNeededAsync(UserMessagePosted signal, bool isSharedRoomMention = false, CancellationToken ct = default)
    {
        if (!ShouldDispatchTurn(signal, isSharedRoomMention)) { return; }
        if (grain.NeuronContextValue.ClassOf("behavior.host") is not null && await IsCustomInoRouterMountedAsync(ct))
        {
            return;
        }

        var agentId = ResolveAgentHandle(signal, isSharedRoomMention);
        var runId = EntryIds.RunOf(signal.EntryId);
        SetPendingRun(runId);
        grain.LaunchBackgroundTurn(new AgentTurnRequest(
            agentId,
            grain.NeuronIdValue.FullKey(),
            signal.Text,
            signal.EntryId.Value,
            ModelId: signal.ModelId,
            OriginPersonAccount: signal.AuthorAccount));
    }

    private string ResolveAgentHandle(UserMessagePosted signal, bool isSharedRoomMention)
    {
        if (isSharedRoomMention)
        {
            return State.Agents.FirstOrDefault()?.AgentId ?? SharedRoomAgentPolicy.DefaultRoomAgentId;
        }

        var target = signal.TargetAgentHandle?.Trim().TrimStart('@');
        if (!string.IsNullOrWhiteSpace(target)) { return target; }
        return !string.IsNullOrWhiteSpace(State.LeadAgentId)
            ? State.LeadAgentId.Trim().TrimStart('@')
            : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
    }

    private bool ShouldDispatchTurn(UserMessagePosted signal, bool isSharedRoomMention)
    {
        if (signal.EntryId.Value.StartsWith("heard/", StringComparison.Ordinal)
            || signal.EntryId.Value.StartsWith("voice/", StringComparison.Ordinal))
        {
            return false;
        }

        if (!isSharedRoomMention
            && signal.Attachments is { Length: > 0 } atts
            && atts.All(static a => AttachmentValidator.IsSqliteMediaType(a.MediaType))
            && (string.IsNullOrWhiteSpace(signal.Text) || signal.Text.Contains("import", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (!isSharedRoomMention && State.Agents.Length > 0 && State.Agents.All(static a => !string.IsNullOrWhiteSpace(a.Definition.Responder)))
        {
            return false;
        }

        if (signal.Text.TrimStart().StartsWith("/experience ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var defaultAgent = !string.IsNullOrWhiteSpace(State.LeadAgentId)
            ? State.LeadAgentId.Trim().TrimStart('@')
            : (State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId);
        var target = signal.TargetAgentHandle?.Trim().TrimStart('@');
        return isSharedRoomMention
            || string.IsNullOrWhiteSpace(target)
            || string.Equals(target, defaultAgent, StringComparison.OrdinalIgnoreCase)
            || State.Agents.Any(a => string.Equals(a.AgentId, target, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<bool> IsCustomInoRouterMountedAsync(CancellationToken ct)
    {
        try
        {
            using var _ = Sup.OwnModuleIfForeign();
            var host = grain.BrainValue.Get<IBehaviorHost>(new NeuronId(grain.NeuronIdValue.Brain, "behavior.host", IBehaviorHost.DefaultKey));
            var mounted = await host.ListMounted(ct);
            return Array.Exists(mounted, static m =>
                string.Equals(m.ScriptId, "ino/ino-router", StringComparison.Ordinal)
                && m.Status is BehaviorMountStatus.Mounted or BehaviorMountStatus.Running);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private async Task HandleResponderTimeoutAsync()
    {
        var parked = _parkedResponder;
        ClearParkedResponder();
        if (parked is null || State.ActiveRun is not { } open || !string.Equals(open.RunId, parked.RunId, StringComparison.Ordinal))
        {
            return;
        }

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
        if (parked.IsShared) { await Sup.Room.NudgeDirectoriesAsync(State); }
    }
}
