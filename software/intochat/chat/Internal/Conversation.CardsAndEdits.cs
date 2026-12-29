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

        var idx = State.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (idx < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' was not found.");
        }

        var updatedMessages = new List<ChatMessageDto>(State.Messages);
        updatedMessages[idx] = State.Messages[idx] with { Text = newText, Edited = true };
        var next = State with { Messages = updatedMessages, Revision = State.Revision + 1 };
        await Save(next, new ConversationChanged(Id.Key, next.Revision));
        if (_observers is not null)
        {
            await _observers.Notify(o => o.OnConversationChanged(next.Revision));
        }
    }

    public async Task DeleteMessageAsync(string entryId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        RequireAuthorizedCaller(null, null);

        var idx = State.Messages.FindIndex(m => string.Equals(m.EntryId, entryId, StringComparison.Ordinal));
        if (idx < 0)
        {
            throw new KeyNotFoundException($"Message '{entryId}' was not found.");
        }

        var updatedMessages = new List<ChatMessageDto>(State.Messages);
        updatedMessages[idx] = State.Messages[idx] with { Text = string.Empty, Deleted = true };
        var next = State with { Messages = updatedMessages, Revision = State.Revision + 1 };
        await Save(next, new ConversationChanged(Id.Key, next.Revision));
        if (_observers is not null)
        {
            await _observers.Notify(o => o.OnConversationChanged(next.Revision));
        }
    }
}
