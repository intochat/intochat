using IntoChat.Chat;
using IntoChat.Graph;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Prompts;
using IntoChat.Modules.AI.Resonance;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Apps;

internal sealed partial class ChatShelfNeuron
{
    private async Task HandleManageThreadAsync(ManageChatThread req, CancellationToken ct)
    {
        if (!IsSameBrainCaller() && req.Action == ChatThreadAction.Leave)
        {
            var foreignAck = await AskThreadAsync<ChatAck>(ChatDefaults.ThreadId(Id.Brain, req.ThreadId.Trim()), req, ct);
            await Publish(foreignAck);
            return;
        }

        RequireOwnerBrain();
        var cleanId = string.IsNullOrWhiteSpace(req.ThreadId) ? ChatWorkspaceDomain.MainThreadId : req.ThreadId.Trim();
        switch (req.Action)
        {
            case ChatThreadAction.Open:
                var opened = await OpenEntryCoreAsync(cleanId, "thread-opened");
                var summary = ChatWorkspaceDomain.ToSummary(Id.Brain, opened);
                await Publish(new ChatThreadResult(summary));
                await Publish(new ChatAck(opened.Id, State.Revision, Thread: summary));
                return;
            case ChatThreadAction.Rename:
                var validTitle = Threads.ValidTitle(req.Value);
                await UpdateEntryRequiredAsync(cleanId, e => e with { Title = validTitle }, "thread-renamed");
                try { await SendThreadAsync(ResolveThreadNeuronId(cleanId), req with { Value = validTitle }, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Logger.LogDebug(ex, "Rename sync skipped."); }
                break;
            case ChatThreadAction.Archive:
                if (ChatWorkspaceDomain.IsMain(cleanId)) { throw new InvalidOperationException("The pinned 'main' thread cannot be archived."); }
                await UpdateEntryRequiredAsync(cleanId, e => e with { Archived = true }, "thread-archived");
                break;
            case ChatThreadAction.Restore:
                await UpdateEntryRequiredAsync(cleanId, e => e with { Archived = false }, "thread-restored");
                break;
            case ChatThreadAction.SetFavourite:
                _ = FindEntry(cleanId) ?? await OpenEntryCoreAsync(cleanId);
                await UpdateEntryRequiredAsync(cleanId, e => e with { IsFavourite = req.Flag }, "thread-favourite");
                break;
            case ChatThreadAction.SetPinned:
                _ = FindEntry(cleanId) ?? await OpenEntryCoreAsync(cleanId);
                await UpdateEntryRequiredAsync(cleanId, e => e with { IsPinned = req.Flag }, "thread-pinned");
                break;
            case ChatThreadAction.SetFolder:
                var folder = Threads.ValidFolder(req.Value);
                await UpdateEntryRequiredAsync(cleanId, e => e with { Folder = folder }, "thread-folder");
                break;
            case ChatThreadAction.MarkRead:
                ArgumentOutOfRangeException.ThrowIfNegative(req.Revision);
                await UpdateEntryRequiredAsync(cleanId, e =>
                {
                    var nextRead = Math.Max(e.LastReadRevision, req.Revision);
                    return e with { LastReadRevision = nextRead, UnreadCount = ComputeUnread(e.LastRevision, nextRead) };
                }, "thread-read");
                break;
            case ChatThreadAction.Leave:
                await LeaveThreadCoreAsync(cleanId, ct);
                break;
            case ChatThreadAction.SelectModel:
                await SelectModelCoreAsync(cleanId, req.Value, req.Flag, ct);
                break;
            case ChatThreadAction.ClearToday:
                var cleared = await ClearTodayCoreAsync();
                await Publish(new ChatAck(ChatWorkspaceDomain.MainThreadId, State.Revision, Count: cleared));
                return;
        }

        await Publish(new ChatAck(cleanId, State.Revision));
    }

    private async Task UpdateEntryRequiredAsync(string id, Func<ThreadEntry, ThreadEntry> change, string shelfAction)
    {
        ValidEntryId(id);
        var existing = FindEntry(id) ?? throw new KeyNotFoundException($"No thread '{id}' is indexed.");
        var next = change(existing);
        if (next != existing)
        {
            await WriteShelfStateAsync(ReplaceEntry(next), State.ActiveThreadId, shelfAction: shelfAction, shelfThreadId: id);
        }
        else
        {
            await Publish(new ChatShelfChanged(shelfAction, id));
        }
    }

    private async Task LeaveThreadCoreAsync(string cleanId, CancellationToken ct)
    {
        if (ChatWorkspaceDomain.IsMain(cleanId)) { throw new InvalidOperationException("Cannot leave the primary 'main' thread."); }
        var entry = FindEntry(cleanId);
        var convId = ResolveThreadNeuronId(cleanId, entry);
        try { await SendThreadAsync(convId, new ManageChatThread(cleanId, ChatThreadAction.Leave), ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Logger.LogDebug(ex, "Leave thread skipped."); }

        var match = FindByThreadOrId(convId, Threads.EntryIdFor(Id.Brain, convId));
        var remaining = match is null ? State.Entries : State.Entries.Where(e => e.Id != match.Id).ToArray();
        var nextActive = string.Equals(State.ActiveThreadId, match?.Id ?? cleanId, StringComparison.Ordinal) ? ChatWorkspaceDomain.MainThreadId : State.ActiveThreadId;
        await WriteShelfStateAsync(remaining, nextActive, convId, "left", "thread-left", cleanId);
    }

    private async Task SelectModelCoreAsync(string cleanId, string? rawModel, bool makeDefault, CancellationToken ct)
    {
        if (rawModel is not null && (string.IsNullOrWhiteSpace(rawModel) || rawModel.Length > Threads.ModelChoiceMax || rawModel.Any(char.IsControl)))
        {
            throw new ArgumentException($"A model choice is null or 1 to {Threads.ModelChoiceMax} characters.", nameof(rawModel));
        }

        var entry = FindEntry(cleanId) ?? await OpenEntryCoreAsync(cleanId);
        var cleanModel = rawModel?.Trim();
        await WriteShelfStateAsync(ReplaceEntry(entry with { ModelChoice = cleanModel }), State.ActiveThreadId, shelfAction: "model-selected", shelfThreadId: entry.Id);
        if (makeDefault && !string.IsNullOrWhiteSpace(cleanModel) && OptionalUserSettings is { } settingsNeuron)
        {
            await settingsNeuron.SetRole(ModelRole.Chat, new ModelId(cleanModel));
        }

        if (!string.IsNullOrWhiteSpace(cleanModel) && entry.TrustPosture == ThreadTrustPosture.OwnerTrusted)
        {
            await EnsureAssistantSeatedAsync(ResolveThreadNeuronId(entry.Id, entry), new ModelId(cleanModel), forceReseat: true, ct);
        }
    }

    private async Task<int> ClearTodayCoreAsync()
    {
        var cleared = 0;
        var updated = State.Entries.Select(e =>
        {
            if (!ChatWorkspaceDomain.ShouldClearToday(e)) { return e; }
            cleared++;
            return e with { Archived = true };
        }).ToArray();

        if (cleared > 0)
        {
            await WriteShelfStateAsync(updated, ChatWorkspaceDomain.MainThreadId, shelfAction: "today-cleared", shelfThreadId: null);
        }
        return cleared;
    }

    internal async Task EnsureAssistantSeatedAsync(NeuronId convId, ModelId? explicitModel, bool forceReseat, CancellationToken ct)
    {
        AgentDefinition? existing = null;
        if (!forceReseat)
        {
            try { existing = (await AskThreadAsync<ChatSeatedAgentSnapshot>(convId, new ReadChatSeatedAgent(convId.Key, InoAssistantDefinition.DefaultAgentId), ct)).Definition; }
            catch (Exception ex) when (ex is not OperationCanceledException) { Logger.LogDebug(ex, "Seated agent check skipped."); }
        }

        var settings = OptionalUserSettings is { } s ? await SafeReadSettingsAsync(s) : null;
        var def = InoAssistantDefinition.For(settings, explicitModel);
        if (!forceReseat && existing is not null && explicitModel is null)
        {
            if (string.Equals(existing.Instructions, def.Instructions, StringComparison.Ordinal)) { return; }
            def = def with
            {
                Model = existing.Model ?? def.Model,
                Contexts = existing.Contexts is { Length: > 0 } ? existing.Contexts : def.Contexts,
            };
        }

        await SendThreadAsync(convId, new SeatChatAgent(convId.Key, InoAssistantDefinition.DefaultAgentId, def), ct);
    }

    private async Task<UserSettingsState?> SafeReadSettingsAsync(IUserSettings settingsNeuron)
    {
        try { return await settingsNeuron.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Logger.LogDebug(ex, "UserSettings read skipped."); return null; }
    }

    private async Task DispatchReactionCognitiveFeedbackAsync(
        NeuronId convId, string threadId, EntryId targetId, string emoji, CancellationToken ct)
    {
        var isPositive = emoji is "👍" or "👍🏻" or "👍🏼" or "👍🏽" or "👍🏾" or "👍🏿" or "+1";
        var isNegative = emoji is "❌" or "👎" or "👎🏻" or "👎🏼" or "👎🏽" or "👎🏾" or "👎🏿" or "-1";
        var isMemoryPin = emoji is "🧠";
        if (!isPositive && !isNegative && !isMemoryPin) { return; }

        Said? targetSaid;
        try { targetSaid = (await ReadConversationViewAsync(convId, null, ct)).Entries.OfType<Said>().FirstOrDefault(s => s.Id == targetId && !s.Deleted); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Logger.LogDebug(ex, "Reaction read skipped."); return; }
        if (targetSaid is null) { return; }

        var cleanThread = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        if ((isPositive || isNegative) && targetSaid.By is Participant.Assistant)
        {
            var turnId = targetSaid.GiReceipt?.TurnId is { Length: > 0 } t ? t : (EntryIds.RunOf(targetId) ?? targetId.Value);
            var baseReceipt = targetSaid.GiReceipt ?? new GiTurnReceipt { TurnId = turnId, TimestampUtc = Context.Time.GetUtcNow(), Confidence = isPositive ? 1.0 : 0.1 };
            try { await SendThreadAsync(convId, new AttachGiReceiptInternal(turnId, baseReceipt with { OutcomeStatus = isPositive ? "ConfirmedPositive" : "InhibitedNegative" }), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Logger.LogDebug(ex, "AttachGiReceipt skipped."); }

            if (OptionalResonanceField is { } resonance)
            {
                await TryObserveResonanceAsync(resonance, baseReceipt, cleanThread, turnId, targetId, targetSaid.Text, emoji, isPositive ? 1.0f : -1.0f, isNegative, ct);
            }
        }

        if (isMemoryPin && !string.IsNullOrWhiteSpace(targetSaid.Text) && OptionalBrainMemory is { } memory)
        {
            try { await memory.RememberFactOrRule($"chat:{cleanThread}", targetSaid.Text.Trim(), "fact", "owner", 8, ct: ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Logger.LogDebug(ex, "BrainMemory pin skipped."); }
        }
    }

    private async Task TryObserveResonanceAsync(
        IResonanceField resonance, GiTurnReceipt baseReceipt, string cleanThread, string turnId,
        EntryId targetId, string text, string emoji, float score, bool isNegative, CancellationToken ct)
    {
        try
        {
            var tied = baseReceipt.WokenZettelIds is { Length: > 0 } z ? z : baseReceipt.ActiveSkillIds;
            var primaryKnot = $"turn:{cleanThread}:{turnId}";
            await resonance.Observe(new KnotObservation(primaryKnot, KnotModality.Text, null, $"conversations/{cleanThread}", tied ?? [], OutcomeScore: score, Summary: text.Length <= 240 ? text : text[..240]), ct);
            if (isNegative && tied is { Length: > 0 })
            {
                await resonance.Inhibit(new KnotInhibition(primaryKnot, tied, -1.0f, $"User reacted {emoji} on entry {targetId.Value}."), ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Logger.LogDebug(ex, "Resonance feedback skipped."); }
    }
}
