using IntoChat.Capabilities.Compute;
using IntoChat.Chat;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Modules.AI.Conversations;

internal sealed class ConversationTurnStreamService(
    ConversationNeuron grain,
    ChatThreadTurnCoordinator coordinator,
    ConversationReplyCommitter committer)
{
    private ConversationState State => grain.StateValue;
    private ConversationSupport Sup => grain.Sup;

    public async Task<ReplyHandle> BeginReplyAsync(string agentHandle, string? inReplyToId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        grain.RequireSameBrainAccess();
        var cleanHandle = agentHandle.Trim();
        var replyId = !string.IsNullOrWhiteSpace(inReplyToId) && EntryIds.RunOf(new EntryId(inReplyToId.Trim())) is { } parsed
            ? parsed
            : Guid.NewGuid().ToString("N");
        var entryId = EntryIds.Reply(replyId);
        coordinator.ClearPendingRun(replyId);
        var (nextState, startedHandle, preCancelled) = AgentRunLifecycle.Begin(State, replyId, entryId, cleanHandle, grain.Clock.GetUtcNow(), TraceContext.Current?.TraceId);
        if (preCancelled) { return startedHandle; }
        grain.Replies[replyId] = new ConversationReplyBuffer(cleanHandle, entryId);
        await grain.CommitStateAsync(nextState, announce: true);
        return new ReplyHandle(replyId, entryId, cleanHandle, State.Revision);
    }

    public async Task<TurnSlice> BeginTurnSliceAsync(string agentHandle, string? inReplyToId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentHandle);
        grain.RequireSameBrainAccess();
        var cleanHandle = agentHandle.Trim();
        var replyId = !string.IsNullOrWhiteSpace(inReplyToId) && EntryIds.RunOf(new EntryId(inReplyToId.Trim())) is { } parsed
            ? parsed
            : Guid.NewGuid().ToString("N");
        var entryId = EntryIds.Reply(replyId);
        return await BuildAndCommitTurnSliceAsync(cleanHandle, inReplyToId, replyId, entryId);
    }

    public async Task AppendCompactionCheckpointAsync(string agentHandle, EntryId upTo, string summaryMarkdown)
    {
        grain.RequireSameBrainAccess();
        if (string.IsNullOrWhiteSpace(summaryMarkdown) || string.IsNullOrWhiteSpace(upTo.Value)) { return; }
        var cleanAgent = string.IsNullOrWhiteSpace(agentHandle) ? Sup.DefaultAgentId : agentHandle.Trim().TrimStart('@');
        var maskedSummary = await Sup.Mask(summaryMarkdown.Trim());
        if (string.IsNullOrWhiteSpace(maskedSummary)) { return; }

        var log = await ReadEffectiveLogAsync();
        if (!log.Any(item => item.Entry.Id == upTo)) { return; }

        var lastSummaryIndex = ConversationLog.LastSummaryIndex(log);
        if (lastSummaryIndex >= 0 && log[lastSummaryIndex].Entry is Summarized existing && existing.UpTo == upTo) { return; }
        var summaryEntry = new Summarized(EntryIds.Summary(Guid.NewGuid().ToString("N")), new Participant.Assistant(cleanAgent), grain.Clock.GetUtcNow(), maskedSummary, upTo);
        await grain.CommitStateAsync(State with { Log = ConversationLog.Append(State.Log, State.Revision + 1, summaryEntry) }, announce: false);
    }

    public async Task StreamDeltaAsync(string replyId, string textDelta, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        grain.RequireSameBrainAccess();
        if (string.IsNullOrEmpty(textDelta) || AgentRunLifecycle.IsTombstoned(State, replyId)) { return; }
        var buf = grain.Replies.TryGetValue(replyId, out var found)
            ? found
            : (grain.Replies[replyId] = new ConversationReplyBuffer(Sup.DefaultAgentId, EntryIds.Reply(replyId)));
        var holdback = buf.Holdback ??= await Sup.TailLength();
        var at = buf.StreamedLength;
        var delta = await buf.AppendAndMaskSafeDeltaAsync(textDelta, holdback, Sup.Mask);
        if (delta.Length > 0 && !AgentRunLifecycle.IsTombstoned(State, replyId))
        {
            await grain.PublishEphemeralSignalAsync(new TextDelta(grain.ConvId, buf.EntryId, delta) { At = at });
        }
    }

    public async Task CompleteReplyAsync(string replyId, UiCardPayload[]? cards, string? singleTool, CancellationToken ct, string? modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        grain.RequireSameBrainAccess();
        grain.Replies.Remove(replyId, out var buf);
        if (AgentRunLifecycle.IsTombstoned(State, replyId)) { return; }
        var masked = buf is not null ? await FlushBufferDeltaAsync(replyId, buf) : await Sup.Mask(State.ActiveRun?.Reply ?? string.Empty);
        ModelId? model = !string.IsNullOrWhiteSpace(modelId) ? new ModelId(modelId.Trim()) : null;
        await committer.CommitAssistantReplyAsync(replyId, buf?.EntryId ?? EntryIds.Reply(replyId), buf?.AgentHandle ?? Sup.DefaultAgentId, masked, model, Visibility.Everyone, cards, State.Replacing, singleTool, ct, requireOpenOrFreshRun: true);
    }

    public async Task AttachGiReceiptAsync(string replyId, GiTurnReceipt receipt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ArgumentNullException.ThrowIfNull(receipt);
        grain.RequireSameBrainAccess();
        var cleanId = replyId.Trim();
        var replyEntryId = EntryIds.Reply(cleanId);
        if (TryPatchReceiptInLog(cleanId, replyEntryId, receipt, out var patchedLog))
        {
            await grain.CommitStateAsync(State with { Log = patchedLog }, announce: true);
            return;
        }

        if (grain.Services?.GetService(typeof(IConversationStore)) is IConversationStore convStore)
        {
            var nextRev = State.Revision + 1;
            var updated = await convStore.UpdateSaidAsync(
                grain.NeuronIdValue.Brain,
                grain.ConvId,
                replyEntryId,
                nextRev,
                s => s with { GiReceipt = receipt });
            if (updated is null && !string.Equals(replyEntryId.Value, cleanId, StringComparison.Ordinal))
            {
                updated = await convStore.UpdateSaidAsync(
                    grain.NeuronIdValue.Brain,
                    grain.ConvId,
                    new EntryId(cleanId),
                    nextRev,
                    s => s with { GiReceipt = receipt });
            }

            if (updated is not null)
            {
                await grain.CommitStateAsync(State, announce: true, appendNewToStore: false);
                return;
            }
        }

        if (grain.Replies.ContainsKey(cleanId) || (State.ActiveRun is { } active && string.Equals(active.RunId, cleanId, StringComparison.Ordinal)))
        {
            grain.PendingGiReceipts[cleanId] = receipt;
        }
    }

    public async Task FailReplyAsync(string replyId, string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        grain.RequireSameBrainAccess();
        grain.Replies.Remove(replyId);
        var (next, applied) = AgentRunLifecycle.TryFail(State, replyId, error, grain.Clock.GetUtcNow());
        if (applied) { await grain.CommitStateAsync(next, announce: true); }
    }

    public async Task RecordToolCallAsync(string replyId, string callId, string toolName, string argumentsJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        grain.RequireSameBrainAccess();
        var hasBuf = grain.Replies.TryGetValue(replyId, out var buf);
        var entry = new Called(EntryIds.Call(replyId, callId), new Participant.Assistant(hasBuf ? buf!.AgentHandle : Sup.DefaultAgentId), grain.Clock.GetUtcNow(), toolName, await Sup.Mask(argumentsJson ?? "{}"));
        var activeRun = State.ActiveRun is { } open && string.Equals(open.RunId, replyId, StringComparison.Ordinal) && buf is not null && buf.Visible.Length > (open.Reply?.Length ?? 0)
            ? open with { Reply = buf.Visible }
            : State.ActiveRun;
        await grain.CommitStateAsync(State with { ActiveRun = activeRun, Log = ConversationLog.Append(State.Log, State.Revision + 1, entry) }, announce: true);
    }

    public async Task RecordToolResultAsync(string replyId, string callId, string toolName, string resultJson, bool ok)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(callId);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        grain.RequireSameBrainAccess();
        var hasBuf = grain.Replies.TryGetValue(replyId, out var buf);
        buf?.Holdback = null;
        var entry = new Returned(EntryIds.Result(replyId, callId), new Participant.Assistant(hasBuf ? buf!.AgentHandle : Sup.DefaultAgentId), grain.Clock.GetUtcNow(), toolName, await Sup.Mask(resultJson ?? "{}"), ok, ConversationCards.FromResult(resultJson));
        await grain.CommitStateAsync(State with { Log = ConversationLog.Append(State.Log, State.Revision + 1, entry) }, announce: true);
    }

    private async Task<LoggedEntry[]> ReadEffectiveLogAsync()
    {
        var log = State.Log;
        if (grain.Services?.GetService(typeof(IConversationStore)) is IConversationStore convStore
            && await convStore.ReadAsync(grain.NeuronIdValue.Brain, grain.ConvId) is { Length: > 0 } stored)
        {
            log = stored.Length >= log.Length
                ? stored
                : [.. stored.Concat(log).DistinctBy(static l => l.Entry.Id).OrderBy(static l => l.Revision)];
        }

        return log;
    }

    private async Task<TurnSlice> BuildAndCommitTurnSliceAsync(string cleanHandle, string? inReplyToId, string replyId, EntryId entryId)
    {
        coordinator.ClearPendingRun(replyId);
        var priorRevision = State.Revision;
        var log = await ReadEffectiveLogAsync();

        var token = cleanHandle.TrimStart('@');
        var seated = State.Agents.FirstOrDefault(a => string.Equals(a.AgentId, token, StringComparison.OrdinalIgnoreCase) || string.Equals(a.Definition.Handle?.TrimStart('@'), token, StringComparison.OrdinalIgnoreCase))?.Definition;
        var currentSaid = !string.IsNullOrWhiteSpace(inReplyToId) ? log.Select(static l => l.Entry).OfType<Said>().LastOrDefault(s => !s.Deleted && string.Equals(s.Id.Value, inReplyToId.Trim(), StringComparison.Ordinal)) : null;
        if (!string.IsNullOrWhiteSpace(inReplyToId) && log.Any(item => item.Entry.Id == entryId))
        {
            return new TurnSlice(new ReplyHandle(replyId, entryId, cleanHandle, priorRevision), priorRevision, State.TrustPosture, State.Title, seated, currentSaid, null, null, [], AlreadyAnswered: true);
        }

        var summaryIndex = ConversationLog.LastSummaryIndex(log);
        var (latestSummary, summaryUpTo, startIndex) = summaryIndex >= 0 && log[summaryIndex].Entry is Summarized sum
            ? (sum.Summary, (EntryId?)sum.UpTo, ConversationLog.CoveredEndIndex(log, summaryIndex) + 1)
            : (null, null, 0);
        var postSummary = log.Skip(startIndex).Select(static l => l.Entry).Where(e => e is not Summarized && (string.IsNullOrWhiteSpace(inReplyToId) || !string.Equals(e.Id.Value, inReplyToId.Trim(), StringComparison.Ordinal))).ToArray();
        var (nextState, startedHandle, preCancelled) = AgentRunLifecycle.Begin(State, replyId, entryId, cleanHandle, grain.Clock.GetUtcNow(), TraceContext.Current?.TraceId);
        if (preCancelled) { return new TurnSlice(startedHandle, priorRevision, State.TrustPosture, State.Title, seated, currentSaid, latestSummary, summaryUpTo, postSummary); }
        grain.Replies[replyId] = new ConversationReplyBuffer(cleanHandle, entryId);
        await grain.CommitStateAsync(nextState, announce: true);
        return new TurnSlice(new ReplyHandle(replyId, entryId, cleanHandle, State.Revision), priorRevision, State.TrustPosture, State.Title, seated, currentSaid, latestSummary, summaryUpTo, postSummary);
    }

    private async Task<string> FlushBufferDeltaAsync(string replyId, ConversationReplyBuffer buf)
    {
        var at = buf.StreamedLength;
        var (fullMasked, tail) = await buf.FlushAsync(Sup.Mask);
        if (tail.Length > 0 && !AgentRunLifecycle.IsTombstoned(State, replyId))
        {
            await grain.PublishEphemeralSignalAsync(new TextDelta(grain.ConvId, buf.EntryId, tail) { At = at });
        }
        return fullMasked;
    }

    private bool TryPatchReceiptInLog(string cleanId, EntryId replyEntryId, GiTurnReceipt receipt, out LoggedEntry[] patchedLog)
    {
        patchedLog = new LoggedEntry[State.Log.Length];
        var updated = false;
        for (var i = 0; i < State.Log.Length; i++)
        {
            var item = State.Log[i];
            if (item.Entry is Said said && (said.Id == replyEntryId || string.Equals(said.Id.Value, cleanId, StringComparison.Ordinal)))
            {
                patchedLog[i] = item with { Entry = said with { GiReceipt = receipt } };
                updated = true;
            }
            else
            {
                patchedLog[i] = item;
            }
        }

        return updated;
    }
}
