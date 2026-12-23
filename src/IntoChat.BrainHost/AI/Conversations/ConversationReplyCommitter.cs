using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.AI.Conversations;

internal sealed class ConversationReplyCommitter(ConversationNeuron grain, ChatThreadTurnCoordinator coordinator)
{
    private ConversationState State => grain.StateValue;
    private ConversationSupport Sup => grain.Sup;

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
        if (!string.IsNullOrWhiteSpace(runId)) { await PostParkedResponderReplyAsync(text, entryId, visibility, runId.Trim()); return; }
        if (State.ActiveRun is not null) { throw new InvalidOperationException("The conversation is answering; post again when the run ends."); }
        await CommitAssistantReplyAsync("post/" + id, entryId, State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId, await Sup.Mask(text), null, visibility, null, null, null, CancellationToken.None);
    }

    public async Task PostCallSummaryAsync(CallSummaryDto summary, string id)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        grain.RequireSameBrainAccess();
        var entryId = EntryIds.Post(id.Trim());
        if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }

        var duration = TimeSpan.FromSeconds(Math.Max(1, summary.DurationSeconds));
        var fallbackText = $"{(string.Equals(summary.Mode, "video", StringComparison.OrdinalIgnoreCase) ? "Video call" : "Voice call")} · {((int)duration.TotalMinutes > 0 ? $"{(int)duration.TotalMinutes} min {duration.Seconds:00} s" : $"{Math.Max(1, duration.Seconds)} s")}";
        var agentId = State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId;
        var assistant = new Participant.Assistant(agentId);
        var said = new Said(
            entryId,
            assistant,
            summary.EndedAt != default ? summary.EndedAt : grain.Clock.GetUtcNow(),
            fallbackText,
            Sender: new SenderIdentity(agentId, State.Agents.FirstOrDefault()?.Definition.DisplayName ?? agentId, SenderKind.Agent),
            Visible: Visibility.Everyone,
            CallSummary: summary);
        await grain.CommitStateAsync(
            State with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(State.Participants, assistant), Log = ConversationLog.Append(State.Log, State.Revision + 1, said) },
            announce: true,
            activityText: fallbackText);
    }

    public async Task VoicedAsync(string heard, string reply, ModelId model, string id)
    {
        if (grain.NeuronContextValue.Caller is { Actor: not Actor.Person })
        {
            throw new IntoChat.Rules.RuleViolationException(new IntoChat.Rules.Rejected("voiced", ["person-only"], ["Only a person participating in the conversation may record a voice exchange."]));
        }

        grain.RequireSameBrainAccess();
        if (State.ActiveRun is not null) { throw new InvalidOperationException("The conversation is answering; wait until the active run completes."); }
        var voiced = await Sup.PrepareVoicedAsync(State, grain.ConvId, grain.CallerAccountId(), heard, reply, model, id);
        if (voiced is null) { return; }
        await grain.CommitStateAsync(voiced.Value.NextState, announce: true, activityText: voiced.Value.Activity);
        await grain.PublishSignalAsync(voiced.Value.UserSignal);
        await grain.PublishSignalAsync(voiced.Value.ReplySignal);
    }

    public async Task StopAsync()
    {
        grain.RequireSameBrainAccess();
        var pendingRunId = coordinator.PendingRunId;
        coordinator.ClearPendingRun();
        coordinator.ClearParkedResponder();
        var partialReply = State.ActiveRun?.Reply;
        if (State.ActiveRun is { } open && grain.Replies.Remove(open.RunId, out var buf) && buf.Raw.Length > 0)
        {
            partialReply = (await buf.FlushAsync(Sup.Mask)).FullMasked;
        }

        var (next, stoppedId, changed) = AgentRunLifecycle.Stop(State, pendingRunId, partialReply, grain.Clock.GetUtcNow());
        if (changed) { await grain.CommitStateAsync(next, announce: true); }
        if (stoppedId is not null) { grain.CancelActiveTurn(stoppedId); }
    }

    public async Task<string> RegenerateAsync(EntryId reply, CancellationToken ct)
    {
        grain.RequireSameBrainAccess();
        var targetRunId = EntryIds.RunOf(reply);
        if (string.IsNullOrEmpty(targetRunId) || reply != EntryIds.Reply(targetRunId))
        {
            throw new ArgumentException("Regenerate requires a reply entry id.", nameof(reply));
        }

        var latestRun = State.Runs.LastOrDefault(static r => !r.Posted);
        if (latestRun is null || !string.Equals(latestRun.RunId, targetRunId, StringComparison.Ordinal) || ConversationLog.IsSuperseded(State.Log, reply))
        {
            throw new InvalidOperationException("Only the latest run's reply can be regenerated.");
        }

        var newRunId = Guid.NewGuid().ToString("N");
        var promptEntry = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(static s => !s.Deleted && s.By is Participant.Human);
        await grain.CommitStateAsync(State with { Replacing = reply }, announce: false);
        var signal = new UserMessagePosted(grain.ConvId, EntryIds.Said(newRunId), promptEntry?.Text ?? latestRun.UserText, grain.CallerAccountId().Value, State.TrustPosture, State.Revision);
        await grain.PublishSignalAsync(signal);
        await coordinator.DispatchTurnIfNeededAsync(signal, isSharedRoomMention: false, ct);
        return newRunId;
    }

    public async Task CommitEntryMutationAsync(EntryId target, Func<Said, string, Said> transform)
    {
        var account = await Sup.Room.RequireSeat(State, requireEditor: true);
        var nextRev = State.Revision + 1;
        var updatedInStore = false;
        var log = State.Log;
        if (grain.Services?.GetService<IConversationStore>() is { } convStore)
        {
            updatedInStore = await convStore.UpdateSaidAsync(grain.NeuronIdValue.Brain, grain.ConvId, target, nextRev, said => transform(said, account)) is not null;
            if (log.Length == 0 || !log.Any(l => l.Entry.Id == target))
            {
                log = await convStore.ReadAsync(grain.NeuronIdValue.Brain, grain.ConvId) is { Length: > 0 } stored ? stored : log;
            }
        }

        var replaced = log.Any(l => l.Entry.Id == target)
            ? ConversationLog.Replace(log, target, nextRev, said => transform(said, account))
            : updatedInStore ? log : throw new KeyNotFoundException($"Conversation entry '{target.Value}' was not found.");
        var mutated = State with { Log = replaced };
        await grain.CommitStateAsync(mutated, announce: true, appendNewToStore: false);
    }

    public async Task<ConversationEntry> CommitAssistantReplyAsync(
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
        _ = ct;
        if (AgentRunLifecycle.IsTombstoned(State, replyId)
            || (requireOpenOrFreshRun && (State.ActiveRun is not { } active || !string.Equals(active.RunId, replyId, StringComparison.Ordinal))))
        {
            return new Said(entryId, new Participant.Assistant(agentHandle), grain.Clock.GetUtcNow(), string.Empty);
        }

        var userText = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(static s => !s.Deleted && s.By is Participant.Human)?.Text
            ?? State.ActiveRun?.UserText
            ?? string.Empty;
        var (next, builtEntry, builtSignal) = Sup.PrepareAssistantReply(State, grain.ConvId, replyId, entryId, agentHandle, maskedText, model, visibility, cards, replaces);
        next = PatchPendingGiReceipt(replyId, next, ref builtEntry);
        await grain.CommitStateAsync(next, announce: true);
        if (builtSignal is not null) { await grain.PublishSignalAsync(builtSignal); }
        await PublishTurnSettledAndIndexAsync(State.TrustPosture, replyId, agentHandle, userText, maskedText, singleTool);
        return builtEntry;
    }

    private async Task PostParkedResponderReplyAsync(string text, EntryId entryId, Visibility visibility, string trimmedRunId)
    {
        var parked = coordinator.CurrentParkedResponder;
        if (parked is null || !string.Equals(parked.RunId, trimmedRunId, StringComparison.Ordinal))
        {
            if (State.Runs.Any(r => string.Equals(r.RunId, trimmedRunId, StringComparison.Ordinal))) { return; }
            throw new UnauthorizedAccessException("Only the seated responder for a parked run may reply to it.");
        }

        if (grain.RequireCallerIdentity().Actor is not Actor.App app || !string.Equals(app.Key, parked.Responder, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Caller is not authorized to reply for responder seat '{parked.AgentId}'.");
        }

        coordinator.ClearParkedResponder();
        await CommitAssistantReplyAsync(parked.RunId, entryId, parked.AgentId, await Sup.Mask(text), null, visibility, null, null, null, CancellationToken.None);
    }

    private ConversationState PatchPendingGiReceipt(string replyId, ConversationState next, ref ConversationEntry builtEntry)
    {
        if (!grain.PendingGiReceipts.Remove(replyId, out var pendingReceipt) || builtEntry is not Said builtSaid) { return next; }
        var patchedSaid = builtSaid with { GiReceipt = pendingReceipt };
        var patchedLog = next.Log.ToArray();
        for (var i = patchedLog.Length - 1; i >= 0; i--)
        {
            if (patchedLog[i].Entry.Id == builtSaid.Id) { patchedLog[i] = patchedLog[i] with { Entry = patchedSaid }; break; }
        }

        builtEntry = patchedSaid;
        return next with { Log = patchedLog };
    }

    private async Task PublishTurnSettledAndIndexAsync(
        ThreadTrustPosture posture, string replyId, string agentHandle, string userText, string maskedText, string? singleTool)
    {
        if (posture != ThreadTrustPosture.CrossBrainShared && (!string.IsNullOrWhiteSpace(userText) || !string.IsNullOrWhiteSpace(maskedText)))
        {
            var normalizedAgent = string.IsNullOrWhiteSpace(agentHandle) ? Sup.DefaultAgentId : agentHandle.Trim().TrimStart('@');
            var settled = new Agents.Signals.TurnSettled(
                grain.ConvId.Value,
                replyId,
                normalizedAgent,
                Agents.Signals.TurnSettled.Clip(userText),
                Agents.Signals.TurnSettled.Clip(maskedText))
            {
                MemoryScopeKey = $"memory/bots/{normalizedAgent.ToLowerInvariant()}",
                SingleTool = string.IsNullOrWhiteSpace(singleTool) ? null : singleTool.Trim(),
            };
            await grain.PublishSignalAsync(settled);
        }
    }
}
