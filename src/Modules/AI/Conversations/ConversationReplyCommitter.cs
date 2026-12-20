using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed class ConversationReplyCommitter(ConversationNeuron grain, ConversationResponderService responder)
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

    public async Task PostCallSummaryAsync(CallSummaryDto summary, string id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        grain.RequireSameBrainAccess();
        var entryId = EntryIds.Post(id.Trim());
        var duration = TimeSpan.FromSeconds(Math.Max(1, summary.DurationSeconds));
        var fallbackText = $"{(string.Equals(summary.Mode, "video", StringComparison.OrdinalIgnoreCase) ? "Video call" : "Voice call")} · {((int)duration.TotalMinutes > 0 ? $"{(int)duration.TotalMinutes} min {duration.Seconds:00} s" : $"{Math.Max(1, duration.Seconds)} s")}";
        var agentId = State.Agents.FirstOrDefault()?.AgentId ?? Sup.DefaultAgentId;
        await grain.WriteGate.WaitAsync(ct);
        try
        {
            if (State.Log.Any(item => item.Entry.Id == entryId)) { return; }
            var assistant = new Participant.Assistant(agentId);
            var said = new Said(entryId, assistant, summary.EndedAt != default ? summary.EndedAt : grain.Clock.GetUtcNow(), fallbackText,
                Sender: new SenderIdentity(agentId, State.Agents.FirstOrDefault()?.Definition.DisplayName ?? agentId, SenderKind.Agent), Visible: Visibility.Everyone, CallSummary: summary);
            await grain.CommitStateAsync(State with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(State.Participants, assistant), Log = ConversationLog.Append(State.Log, State.Revision + 1, said) }, announce: true, activityText: fallbackText);
        }
        finally { grain.WriteGate.Release(); }
    }

    public async Task VoicedAsync(string heard, string reply, ModelId model, string id)
    {
        if (grain.NeuronContextValue.Caller is { Actor: not Actor.Person }) { throw new DigitalBrain.Rules.RuleViolationException(new DigitalBrain.Rules.Rejected("voiced", ["person-only"], ["Only a person participating in the conversation may record a voice exchange."])); }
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
            var pendingRunId = responder.PendingWatchdogRunId;
            responder.CancelWatchdog();
            responder.ClearParkedResponder();
            var partialReply = State.ActiveRun?.Reply;
            if (State.ActiveRun is { } open && grain.Replies.Remove(open.RunId, out var buf) && buf.Raw.Length > 0) { partialReply = (await buf.FlushAsync(Sup.Mask)).FullMasked; }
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
            if (latestRun is null || !string.Equals(latestRun.RunId, targetRunId, StringComparison.Ordinal) || ConversationLog.IsSuperseded(State.Log, reply)) { throw new InvalidOperationException("Only the latest run's reply can be regenerated."); }
            var promptEntry = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && s.By is Participant.Human);
            await grain.CommitStateAsync(State with { Replacing = reply }, announce: false);
            signal = new UserMessagePosted(grain.ConvId, EntryIds.Said(newRunId), promptEntry?.Text ?? latestRun.UserText, grain.CallerAccountId().Value, State.TrustPosture, State.Revision);
        }
        finally { grain.WriteGate.Release(); }
        await grain.PublishSignalAsync(signal);
        await responder.RouteOrScheduleWatchdogAsync(signal);
        return newRunId;
    }

    public async Task CommitEntryMutationAsync(EntryId target, Func<Said, string, Said> transform)
    {
        var account = await Sup.Room.RequireSeat(State, requireEditor: true);
        await grain.WriteGate.WaitAsync();
        try
        {
            var (mutated, _) = await ConversationCasPageStore.MutateEntryAcrossPagesAsync(State, grain.NeuronIdValue.Brain, Sup.CasStore, target, State.Revision + 1, said => transform(said, account));
            await grain.CommitStateAsync(mutated, announce: true);
        }
        finally { grain.WriteGate.Release(); }
        if (State.TrustPosture == ThreadTrustPosture.CrossBrainShared) { await Sup.Room.NudgeDirectoriesAsync(State); }
    }

    public async Task<ConversationEntry> CommitAssistantReplyAsync(
        string replyId, EntryId entryId, string agentHandle, string maskedText, ModelId? model,
        Visibility visibility, UiCardPayload[]? cards, EntryId? replaces, string? singleTool, CancellationToken ct, bool requireOpenOrFreshRun = false)
    {
        ConversationEntry entry; AssistantReplyPosted? signal; string userText; ThreadTrustPosture posture;
        await grain.WriteGate.WaitAsync(ct);
        try
        {
            if (AgentRunLifecycle.IsTombstoned(State, replyId) || (requireOpenOrFreshRun && (State.ActiveRun is not { } active || !string.Equals(active.RunId, replyId, StringComparison.Ordinal))))
            {
                return new Said(entryId, new Participant.Assistant(agentHandle), grain.Clock.GetUtcNow(), string.Empty);
            }

            userText = State.Log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && s.By is Participant.Human)?.Text ?? State.ActiveRun?.UserText ?? string.Empty;
            var (next, builtEntry, builtSignal) = Sup.PrepareAssistantReply(State, grain.ConvId, replyId, entryId, agentHandle, maskedText, model, visibility, cards, replaces);
            next = PatchPendingGiReceipt(replyId, next, ref builtEntry);
            await grain.CommitStateAsync(next, announce: true);
            (entry, signal, posture) = (builtEntry, builtSignal, State.TrustPosture);
        }
        finally { grain.WriteGate.Release(); }

        if (signal is not null) { await grain.PublishSignalAsync(signal); }
        await PublishTurnSettledAndIndexAsync(posture, replyId, agentHandle, userText, maskedText, singleTool);
        return entry;
    }

    private async Task PostParkedResponderReplyAsync(string text, EntryId entryId, Visibility visibility, string trimmedRunId)
    {
        var parked = responder.CurrentParkedResponder;
        if (parked is null || !string.Equals(parked.RunId, trimmedRunId, StringComparison.Ordinal))
        {
            if (State.Runs.Any(r => string.Equals(r.RunId, trimmedRunId, StringComparison.Ordinal))) { return; }
            throw new UnauthorizedAccessException("Only the seated responder for a parked run may reply to it.");
        }

        if (grain.RequireCallerIdentity().Actor is not Actor.App app || !string.Equals(app.Key, parked.Responder, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Caller is not authorized to reply for responder seat '{parked.AgentId}'.");
        }

        responder.ClearParkedResponder();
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

    private async Task PublishTurnSettledAndIndexAsync(ThreadTrustPosture posture, string replyId, string agentHandle, string userText, string maskedText, string? singleTool)
    {
        if (posture != ThreadTrustPosture.CrossBrainShared && (!string.IsNullOrWhiteSpace(userText) || !string.IsNullOrWhiteSpace(maskedText)))
        {
            var normalizedAgent = string.IsNullOrWhiteSpace(agentHandle) ? Sup.DefaultAgentId : agentHandle.Trim().TrimStart('@');
            var settled = new Agents.Signals.TurnSettled(grain.ConvId.Value, replyId, normalizedAgent, Agents.Signals.TurnSettled.Clip(userText), Agents.Signals.TurnSettled.Clip(maskedText))
            {
                MemoryScopeKey = $"memory/bots/{normalizedAgent.ToLowerInvariant()}",
                SingleTool = string.IsNullOrWhiteSpace(singleTool) ? null : singleTool.Trim(),
            };
            await grain.PublishSignalAsync(settled);
        }

        if (posture == ThreadTrustPosture.CrossBrainShared)
        {
            await responder.IndexSharedAssistantReplyMemoryAsync(replyId, agentHandle, maskedText);
            await Sup.Room.NudgeDirectoriesAsync(State);
        }
    }
}
