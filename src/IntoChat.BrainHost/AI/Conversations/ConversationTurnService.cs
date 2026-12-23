using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Conversations;

internal sealed class ConversationTurnService(ConversationNeuron grain, ChatThreadTurnCoordinator coordinator)
{
    private const int MaxSayCharacters = 32_000;
    private readonly ConversationReplyCommitter _committer = new(grain, coordinator);
    private ConversationTurnStreamService? _stream;
    private ConversationTurnStreamService Stream => _stream ??= new(grain, coordinator, _committer);
    private ConversationState State => grain.StateValue;
    private ConversationSupport Sup => grain.Sup;

    public async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        if (State.SchemaVersion < ConversationNeuron.CurrentStateSchemaVersion)
        {
            grain.Logger.LogInformation(
                "Migrating ConversationNeuron {ConversationKey} persisted state from schema v{PreviousVersion} to v{CurrentVersion}.",
                grain.NeuronIdValue.FullKey(), State.SchemaVersion, ConversationNeuron.CurrentStateSchemaVersion);
            await grain.StoreStateAsync(ConversationNeuron.MigrateState(State));
        }

        if (State.Members.Length > 0)
        {
            await grain.NeuronContextValue.Wires.Ensure<FriendRemoved>(FriendsDefaults.Id(grain.NeuronIdValue.Brain.Value));
        }

        await Sup.Room.SyncPersistedOffersAsync(State, cancellationToken);
        if (State.ActiveRun is { } open)
        {
            var closed = open with { Status = AgentRunStatus.Interrupted, EndedAt = grain.Clock.GetUtcNow(), Error = "Activation ended before reply completed." };
            await grain.CommitStateAsync(State with { ActiveRun = null, Replacing = null, Runs = ConversationSupport.KeepRun(State.Runs, closed) }, announce: true);
        }
    }

    public async Task OnDeactivateAsync()
    {
        coordinator.ClearPendingRun();
        coordinator.ClearParkedResponder();
        if (State.ActiveRun is { } open && grain.Replies.TryGetValue(open.RunId, out var buf) && buf.Visible.Length > (open.Reply?.Length ?? 0))
        {
            await grain.StoreStateAsync(State with { ActiveRun = open with { Reply = buf.Visible } });
        }
    }

    public async Task<(ConversationEntry Entry, string? RunId)> PostUserMessageCoreAsync(
        string text,
        ModelId? model,
        AttachmentRef[]? attachments,
        string? clientMessageId,
        EntryId? replyTo,
        bool startTurn,
        CancellationToken ct)
    {
        var isShared = State.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        if (!isShared && startTurn && await Sup.ActiveInterruptReasonAsync(State) is { } hold)
        {
            throw new InvalidOperationException("Blocked: " + hold);
        }

        var author = isShared ? await Sup.Room.RequireSeat(State, requireEditor: true) : grain.RequireSameBrainOwner();
        var callerBrain = grain.IsSameBrain() ? grain.NeuronIdValue.Brain : grain.RequireCallerIdentity().Brain;
        var dedupLog = State.Log;
        if (dedupLog.Length == 0
            && !string.IsNullOrWhiteSpace(clientMessageId)
            && grain.Services?.GetService(typeof(IConversationStore)) is IConversationStore convStore)
        {
            dedupLog = await convStore.ReadAsync(grain.NeuronIdValue.Brain, grain.ConvId, ct: ct);
        }

        var prep = await Sup.PrepareUserMessageAsync(State, grain.ConvId, author, grain.IsSameBrain(), callerBrain, text, attachments, clientMessageId, replyTo, MaxSayCharacters, model, dedupLog);
        if (prep.NextState is null) { return (prep.Entry, isShared ? null : EntryIds.RunOf(prep.Entry.Id)); }
        if (prep.Entry is Said { MessageId: { } mid } said && ConversationLog.SaidWithMessageId(dedupLog, mid, said.By) is not null)
        {
            return (prep.Entry, isShared ? null : EntryIds.RunOf(prep.Entry.Id));
        }

        await grain.CommitStateAsync(prep.NextState, announce: true, activityText: prep.Activity);
        var signal = prep.Signal! with { Revision = State.Revision };
        await grain.PublishSignalAsync(signal);
        await RouteAfterCommitAsync(signal, isShared, startTurn, ct);
        return (prep.Entry, isShared ? null : EntryIds.RunOf(prep.Entry.Id));
    }

    public Task<ReplyHandle> BeginReplyAsync(string agentHandle, string? inReplyToId) => Stream.BeginReplyAsync(agentHandle, inReplyToId);
    public Task<TurnSlice> BeginTurnSliceAsync(string agentHandle, string? inReplyToId) => Stream.BeginTurnSliceAsync(agentHandle, inReplyToId);
    public Task AppendCompactionCheckpointAsync(string agentHandle, EntryId upTo, string summaryMarkdown) => Stream.AppendCompactionCheckpointAsync(agentHandle, upTo, summaryMarkdown);
    public Task StreamDeltaAsync(string replyId, string textDelta, CancellationToken ct) => Stream.StreamDeltaAsync(replyId, textDelta, ct);
    public Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards, string? singleTool, CancellationToken ct, string? modelId) => Stream.CompleteReplyAsync(replyId, cards, singleTool, ct, modelId);
    public Task AttachGiReceiptAsync(string replyId, GiTurnReceipt receipt) => Stream.AttachGiReceiptAsync(replyId, receipt);
    public Task FailReplyAsync(string replyId, string error) => Stream.FailReplyAsync(replyId, error);
    public Task RecordToolCallAsync(string replyId, string callId, string toolName, string argumentsJson) => Stream.RecordToolCallAsync(replyId, callId, toolName, argumentsJson);
    public Task RecordToolResultAsync(string replyId, string callId, string toolName, string resultJson, bool ok) => Stream.RecordToolResultAsync(replyId, callId, toolName, resultJson, ok);
    public Task<ConversationEntry> PostReplyAsync(string agentHandle, string text, UiCardPayload[]? cards, CancellationToken ct) => _committer.PostReplyAsync(agentHandle, text, cards, ct);
    public Task PostAsync(string text, string id, Visibility visibility, string? runId) => _committer.PostAsync(text, id, visibility, runId);
    public Task PostCallSummaryAsync(CallSummaryDto summary, string id) => _committer.PostCallSummaryAsync(summary, id);
    public Task VoicedAsync(string heard, string reply, ModelId model, string id) => _committer.VoicedAsync(heard, reply, model, id);
    public Task StopAsync() => _committer.StopAsync();
    public Task<string> RegenerateAsync(EntryId reply, CancellationToken ct) => _committer.RegenerateAsync(reply, ct);
    public Task CommitEntryMutationAsync(EntryId target, Func<Said, string, Said> transform) => _committer.CommitEntryMutationAsync(target, transform);

    private async Task RouteAfterCommitAsync(UserMessagePosted signal, bool isShared, bool startTurn, CancellationToken ct)
    {
        if (isShared)
        {
            if (startTurn && !string.IsNullOrWhiteSpace(signal.TargetAgentHandle))
            {
                if (coordinator.FindResponderSeat(signal.TargetAgentHandle, isShared: true) is { } sharedResponder)
                {
                    await coordinator.ParkResponderRunAsync(signal, sharedResponder, isShared: true);
                }
                else
                {
                    await coordinator.DispatchTurnIfNeededAsync(signal, isSharedRoomMention: true, ct);
                }
            }
            return;
        }

        if (!startTurn) { return; }
        var trimmed = signal.Text.Trim();
        if (trimmed.StartsWith("/experience ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = trimmed["/experience ".Length..].Trim();
            var sp = rest.IndexOf(' ', StringComparison.Ordinal);
            var expId = (sp > 0 ? rest[..sp] : rest).Trim().TrimStart('@');
            if (expId.Length > 0)
            {
                await grain.PublishSignalAsync(new ExperienceRequestRouted(grain.ConvId, signal.EntryId, expId, sp > 0 ? rest[(sp + 1)..].Trim() : rest));
                return;
            }
        }

        if (coordinator.FindResponderSeat(signal.TargetAgentHandle, isShared: false) is { } directResponder)
        {
            await coordinator.ParkResponderRunAsync(signal, directResponder, isShared: false);
        }
        else
        {
            await coordinator.DispatchTurnIfNeededAsync(signal, isSharedRoomMention: false, ct);
        }
    }
}
