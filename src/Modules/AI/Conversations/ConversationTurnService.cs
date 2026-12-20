using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.Logging;
using ContractState = IntoChat.OS.Modules.Flutter.Conversations.ConversationState;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed class ConversationTurnService(ConversationNeuron grain, ConversationResponderService responder)
{
    private const int MaxSayCharacters = 32_000;
    private readonly ConversationReplyCommitter _committer = new(grain, responder);
    private ConversationTurnStreamService? _stream;
    private ConversationTurnStreamService Stream => _stream ??= new(grain, responder, _committer);
    private ConversationState State => grain.StateValue;
    private ConversationSupport Sup => grain.Sup;

    public async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        if (State.SchemaVersion < ConversationNeuron.CurrentStateSchemaVersion)
        {
            grain.Logger.LogInformation("Migrating ConversationNeuron {ConversationKey} persisted state from schema v{PreviousVersion} to v{CurrentVersion}.",
                grain.NeuronIdValue.FullKey(), State.SchemaVersion, ConversationNeuron.CurrentStateSchemaVersion);
            await grain.StoreStateAsync(ConversationNeuron.MigrateState(State));
        }

        if (State.Members.Length > 0) { await grain.NeuronContextValue.Wires.Ensure<FriendRemoved>(FriendsDefaults.Id(grain.NeuronIdValue.Brain.Value)); }
        await Sup.Room.SyncPersistedOffersAsync(State, cancellationToken);
        if (State.ActiveRun is { } open)
        {
            var closed = open with { Status = AgentRunStatus.Interrupted, EndedAt = grain.Clock.GetUtcNow(), Error = "Activation ended before reply completed." };
            await grain.CommitStateAsync(State with { ActiveRun = null, Replacing = null, Runs = ConversationSupport.KeepRun(State.Runs, closed) }, announce: true);
        }
    }

    public async Task OnDeactivateAsync()
    {
        responder.CancelWatchdog();
        responder.ClearParkedResponder();
        if (State.ActiveRun is { } open && grain.Replies.TryGetValue(open.RunId, out var buf) && buf.Visible.Length > (open.Reply?.Length ?? 0))
        {
            await grain.StoreStateAsync(State with { ActiveRun = open with { Reply = buf.Visible } });
        }
    }

    public async Task<ContractState> GetStateAsync(CancellationToken ct)
    {
        if (!grain.IsSameBrain()) { await Sup.Room.RequireSeat(State, requireEditor: false); }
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
        var author = isShared ? await Sup.Room.RequireSeat(State, requireEditor: true) : grain.RequireSameBrainOwner();
        if (!isShared && await Sup.TryImportLegacyAsync(State, grain.CallerAccountId()) is { } imported)
        {
            await grain.WriteGate.WaitAsync(ct);
            try { await grain.CommitStateAsync(imported.NextState, announce: imported.Announce); }
            finally { grain.WriteGate.Release(); }
        }

        var callerBrain = grain.IsSameBrain() ? grain.NeuronIdValue.Brain : grain.RequireCallerIdentity().Brain;
        var prep = await Sup.PrepareUserMessageAsync(State, grain.ConvId, author, grain.IsSameBrain(), callerBrain, text, attachments, clientMessageId, replyTo, MaxSayCharacters, model);
        if (prep.NextState is null) { return prep.Entry; }
        var signal = await CommitUserMessageAsync((Said)prep.Entry, prep.Signal!, prep.Activity, ct);
        if (signal is null) { return prep.Entry; }

        await grain.PublishSignalAsync(signal);
        await responder.IndexHumanTurnMemoryAsync(prep.Entry, author, isShared);
        await DispatchNextTurnAsync(signal, isShared, ct);
        return prep.Entry;
    }

    public Task<ReplyHandle> BeginReplyAsync(string agentHandle, string? inReplyToId, CancellationToken ct) => Stream.BeginReplyAsync(agentHandle, inReplyToId, ct);
    public Task<TurnSlice> BeginTurnSliceAsync(string agentHandle, string? inReplyToId, CancellationToken ct) => Stream.BeginTurnSliceAsync(agentHandle, inReplyToId, ct);
    public Task AppendCompactionCheckpointAsync(string agentHandle, EntryId upTo, string summaryMarkdown, CancellationToken ct) => Stream.AppendCompactionCheckpointAsync(agentHandle, upTo, summaryMarkdown, ct);
    public Task StreamDeltaAsync(string replyId, string textDelta, CancellationToken ct) => Stream.StreamDeltaAsync(replyId, textDelta, ct);
    public Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards, string? singleTool, CancellationToken ct, string? modelId) => Stream.CompleteReplyAsync(replyId, cards, singleTool, ct, modelId);
    public Task AttachGiReceiptAsync(string replyId, GiTurnReceipt receipt, CancellationToken ct) => Stream.AttachGiReceiptAsync(replyId, receipt, ct);
    public Task FailReplyAsync(string replyId, string error, CancellationToken ct) => Stream.FailReplyAsync(replyId, error, ct);
    public Task RecordToolCallAsync(string replyId, string callId, string toolName, string argumentsJson, CancellationToken ct) => Stream.RecordToolCallAsync(replyId, callId, toolName, argumentsJson, ct);
    public Task RecordToolResultAsync(string replyId, string callId, string toolName, string resultJson, bool ok, CancellationToken ct) => Stream.RecordToolResultAsync(replyId, callId, toolName, resultJson, ok, ct);
    public Task<ConversationEntry> PostReplyAsync(string agentHandle, string text, UiCardPayload[]? cards, CancellationToken ct) => _committer.PostReplyAsync(agentHandle, text, cards, ct);
    public Task PostAsync(string text, string id, Visibility visibility, string? runId) => _committer.PostAsync(text, id, visibility, runId);
    public Task PostCallSummaryAsync(CallSummaryDto summary, string id, CancellationToken ct) => _committer.PostCallSummaryAsync(summary, id, ct);
    public Task VoicedAsync(string heard, string reply, ModelId model, string id) => _committer.VoicedAsync(heard, reply, model, id);
    public Task StopAsync() => _committer.StopAsync();
    public Task<string> RegenerateAsync(EntryId reply) => _committer.RegenerateAsync(reply);
    public Task CommitEntryMutationAsync(EntryId target, Func<Said, string, Said> transform) => _committer.CommitEntryMutationAsync(target, transform);

    private async Task<UserMessagePosted?> CommitUserMessageAsync(Said said, UserMessagePosted rawSignal, string? activity, CancellationToken ct)
    {
        await grain.WriteGate.WaitAsync(ct);
        try
        {
            if (said.MessageId is { } mid && ConversationLog.SaidWithMessageId(State.Log, mid, said.By) is not null) { return null; }
            var next = State with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(State.Participants, said.By), Log = ConversationLog.Append(State.Log, State.Revision + 1, said), HandoffLimitNotice = null };
            await grain.CommitStateAsync(next, announce: true, activityText: activity);
            return rawSignal with { Revision = State.Revision };
        }
        finally { grain.WriteGate.Release(); }
    }

    private async Task DispatchNextTurnAsync(UserMessagePosted signal, bool isShared, CancellationToken ct)
    {
        if (isShared)
        {
            await Sup.Room.NudgeDirectoriesAsync(State);
            if (!string.IsNullOrWhiteSpace(signal.TargetAgentHandle))
            {
                if (responder.FindResponderSeat(signal.TargetAgentHandle, isShared: true) is { } sharedResponder) { await responder.ParkResponderRunAsync(signal, sharedResponder, isShared: true, ct); }
                else { await responder.RouteOrScheduleWatchdogAsync(signal, isSharedRoomMention: true, ct); }
            }
            return;
        }

        if (responder.FindResponderSeat(signal.TargetAgentHandle, isShared: false) is { } directResponder) { await responder.ParkResponderRunAsync(signal, directResponder, isShared: false, ct); }
        else { await responder.RouteOrScheduleWatchdogAsync(signal, isSharedRoomMention: false, ct); }
    }
}
