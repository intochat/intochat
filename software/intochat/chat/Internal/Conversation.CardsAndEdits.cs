using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Chat.Contracts;

namespace IntoChat.Software.Chat.Internal;

internal sealed partial class Conversation
{
    public async Task AnswerCardAsync(
        string cardId,
        bool approved,
        IReadOnlyDictionary<string, string>? editedFields = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardId);
        RequireAuthorizedCaller(null, null);

        var updatedMessages = new List<ChatMessageDto>(State.Messages);
        Dictionary<string, string>? settledFields = null;

        for (var i = 0; i < updatedMessages.Count; i++)
        {
            var msg = updatedMessages[i];
            if (msg.Cards is not { Length: > 0 })
            {
                continue;
            }

            var cardIdx = Array.FindIndex(msg.Cards, c => string.Equals(c.CardId, cardId, StringComparison.OrdinalIgnoreCase));
            if (cardIdx < 0)
            {
                continue;
            }

            var card = msg.Cards[cardIdx];
            var merged = new Dictionary<string, string>(card.Fields, StringComparer.OrdinalIgnoreCase);
            if (editedFields is not null)
            {
                foreach (var (k, v) in editedFields)
                {
                    merged[k] = v;
                }
            }

            var updatedCards = (ChatCardStateDto[])msg.Cards.Clone();
            updatedCards[cardIdx] = card with
            {
                Fields = merged,
                Status = approved ? "Approved" : "Rejected",
                AnsweredAt = Clock.GetUtcNow(),
            };
            updatedMessages[i] = msg with { Cards = updatedCards };
            settledFields = merged;
            break;
        }

        if (settledFields is null)
        {
            throw new KeyNotFoundException($"Card '{cardId}' was not found in conversation '{Id.Key}'.");
        }

        var next = State with { Messages = updatedMessages, Revision = State.Revision + 1 };
        await SaveAndPublishAsync(next, [
            new ConversationChanged(Id.Key, next.Revision),
            new CardAnswered(Id.Key, cardId, approved, settledFields),
        ], ct);
    }

    public async Task ReactAsync(string entryId, string emoji, bool remove = false, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
        var caller = RequireAuthorizedCaller(null, null);

        var idx = State.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (idx < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' was not found.");
        }

        var msg = State.Messages[idx];
        var reactions = new List<ChatReactionDto>(msg.Reactions ?? []);
        var rIdx = reactions.FindIndex(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));

        if (remove)
        {
            if (rIdx >= 0)
            {
                var remaining = reactions[rIdx].Accounts.Where(a => !string.Equals(a, caller, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (remaining.Length == 0)
                {
                    reactions.RemoveAt(rIdx);
                }
                else
                {
                    reactions[rIdx] = reactions[rIdx] with { Accounts = remaining };
                }
            }
        }
        else if (rIdx >= 0)
        {
            if (!reactions[rIdx].Accounts.Contains(caller, StringComparer.OrdinalIgnoreCase))
            {
                reactions[rIdx] = reactions[rIdx] with { Accounts = [.. reactions[rIdx].Accounts, caller] };
            }
        }
        else
        {
            reactions.Add(new ChatReactionDto(emoji, [caller]));
        }

        var updatedMessages = new List<ChatMessageDto>(State.Messages);
        updatedMessages[idx] = msg with { Reactions = [.. reactions] };
        var next = State with { Messages = updatedMessages, Revision = State.Revision + 1 };
        await Save(next, new ConversationChanged(Id.Key, next.Revision));
        if (_observers is not null)
        {
            await _observers.Notify(o => o.OnConversationChanged(next.Revision));
        }
    }

    public async Task EditMessageAsync(string entryId, string newText, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newText);
        RequireAuthorizedCaller(null, null);

        if (State.ActiveRunId is not null)
        {
            throw new InvalidOperationException("Cannot edit a message while an assistant reply is streaming.");
        }

        var idx = State.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (idx < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' was not found.");
        }

        var existing = State.Messages[idx];
        if (existing.Deleted)
        {
            throw new InvalidOperationException("Cannot edit a deleted message.");
        }

        var trimmed = newText.Trim();
        var updatedMessages = new List<ChatMessageDto>(State.Messages);
        updatedMessages[idx] = existing with { Text = trimmed, Edited = true };

        var isUserMessage = string.Equals(existing.Role, "user", StringComparison.OrdinalIgnoreCase);
        var latestUserIdx = State.Messages.FindLastIndex(
            static m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase) && !m.Deleted);
        var hasTrailingAssistantReply = isUserMessage
            && idx == latestUserIdx
            && State.Messages.Skip(idx + 1).Any(
                static m => string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) && !m.Deleted);

        var dispatchedTurns = new List<AgentTurnRequested>();
        List<string>? removedEntryIds = null;
        if (hasTrailingAssistantReply)
        {
            var routedAgents = State.Meta.RoutedAgentsFor(ExtractMentions(trimmed));
            if (routedAgents.Length > 0)
            {
                removedEntryIds = updatedMessages.Skip(idx + 1).Select(static m => m.EntryId).ToList();
                updatedMessages.RemoveRange(idx + 1, updatedMessages.Count - (idx + 1));
                var turnAuthority = BuildTurnAuthority();
                foreach (var agentHandle in routedAgents)
                {
                    dispatchedTurns.Add(new AgentTurnRequested(
                        ConversationId: Id.Key,
                        UserEntryId: existing.EntryId,
                        AgentHandle: agentHandle,
                        Prompt: trimmed,
                        Authority: turnAuthority,
                        ReplySink: Id,
                        ExplicitModel: State.Meta.ExplicitModel,
                        AttachmentPaths: existing.AttachmentPaths));
                }
            }
        }

        var next = State with { Messages = updatedMessages, Revision = State.Revision + 1 };
        if (dispatchedTurns.Count > 0)
        {
            var signals = new List<Signal>(1 + dispatchedTurns.Count)
            {
                new ConversationChanged(Id.Key, next.Revision),
            };
            signals.AddRange(dispatchedTurns);
            await SaveAndPublishAsync(next, signals, ct);

            await Get<IChatHistory>(this.PeerId<IChatHistory>(ChatDefaults.HistoryDefaultKey))
                .TouchThreadAsync(Id.Key, trimmed, Clock.GetUtcNow(), ct);

            if (searchIndex is not null)
            {
                await searchIndex.UpsertMessageAsync(Id.Brain.Value, Id.Key, next.Meta.Title, existing.EntryId, existing.Role, trimmed, existing.At, ct);
                if (removedEntryIds is { Count: > 0 })
                {
                    await searchIndex.DeleteMessagesAsync(Id.Brain.Value, Id.Key, removedEntryIds, ct);
                }
            }

            if (turnDispatcher is not null)
            {
                var history = updatedMessages
                    .Where(static m => !m.Deleted)
                    .Select(static m => new ChatTurnMessage(m.Role, m.AuthorName, m.Text))
                    .ToArray();
                foreach (var req in dispatchedTurns)
                {
                    await turnDispatcher.DispatchAsync(Id.Brain, req, history, ct);
                }
            }

            return;
        }

        await Save(next, new ConversationChanged(Id.Key, next.Revision));
        if (searchIndex is not null)
        {
            await searchIndex.UpsertMessageAsync(Id.Brain.Value, Id.Key, next.Meta.Title, existing.EntryId, existing.Role, trimmed, existing.At, ct);
        }

        if (_observers is not null)
        {
            await _observers.Notify(o => o.OnConversationChanged(next.Revision));
        }
    }

    public async Task DeleteMessageAsync(string entryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        RequireAuthorizedCaller(null, null);

        if (State.ActiveRunId is not null)
        {
            throw new InvalidOperationException("Cannot delete a message while an assistant reply is streaming.");
        }

        var idx = State.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (idx < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' was not found.");
        }

        var updatedMessages = new List<ChatMessageDto>(State.Messages);
        updatedMessages[idx] = State.Messages[idx] with { Text = string.Empty, Deleted = true };
        var next = State with { Messages = updatedMessages, Revision = State.Revision + 1 };
        await Save(next, new ConversationChanged(Id.Key, next.Revision));
        if (searchIndex is not null)
        {
            await searchIndex.DeleteMessageAsync(Id.Brain.Value, Id.Key, entryId, ct);
        }

        if (_observers is not null)
        {
            await _observers.Notify(o => o.OnConversationChanged(next.Revision));
        }
    }
}
