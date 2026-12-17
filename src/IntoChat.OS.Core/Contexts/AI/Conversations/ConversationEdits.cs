using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.AI.Conversations;

// Reactions, edits and deletes as pure transforms of the log; the conversation decides who may call them and writes the result.
internal static class ConversationEdits
{
    public const int MaxEmojiCharacters = 32;

    public static LoggedEntry[] React(LoggedEntry[] log, long revision, EntryId target, string emoji, string account, bool remove)
        => ConversationLog.Replace(log, target, revision, said => ApplyReactionToSaid(said, emoji, account, remove));

    public static Said ApplyReactionToSaid(Said said, string emoji, string account, bool remove)
    {
        if (said.Deleted)
        {
            throw new InvalidOperationException("Cannot react to a deleted message.");
        }
        var updated = ApplyReaction(said.Reactions ?? [], emoji, account, remove);
        return said with { Reactions = updated.Length > 0 ? updated : null };
    }

    public static LoggedEntry[] Edit(LoggedEntry[] log, long revision, EntryId target, string maskedText, string account, DateTimeOffset now)
        => ConversationLog.Replace(log, target, revision, said => ApplyEditToSaid(said, maskedText, account, now));

    public static Said ApplyEditToSaid(Said said, string maskedText, string account, DateTimeOffset now)
    {
        if (said.Deleted)
        {
            throw new InvalidOperationException("Cannot edit a deleted message.");
        }
        if (said.By is not Participant.Human human || !string.Equals(human.Account.Value, account, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Only the original author may edit a message.");
        }
        return said with { Text = maskedText, EditedAt = now };
    }

    public static LoggedEntry[] Delete(LoggedEntry[] log, long revision, EntryId target, string account, bool isOwner, DateTimeOffset now)
        => ConversationLog.Replace(log, target, revision, said => ApplyDeleteToSaid(said, account, isOwner, now));

    public static Said ApplyDeleteToSaid(Said said, string account, bool isOwner, DateTimeOffset now)
    {
        var isAuthor = said.By is Participant.Human human
            && string.Equals(human.Account.Value, account, StringComparison.Ordinal);
        if (!isAuthor && !isOwner)
        {
            throw new UnauthorizedAccessException("Only the message author or thread owner may delete a message.");
        }
        return said with
        {
            Text = string.Empty,
            Attachments = null,
            Reactions = null,
            EditedAt = now,
            Deleted = true,
        };
    }

    internal static MessageReaction[] ApplyReaction(MessageReaction[] existing, string emoji, string account, bool remove)
    {
        var list = existing.ToList();
        var idx = list.FindIndex(r => string.Equals(r.Emoji, emoji, StringComparison.Ordinal));
        if (remove)
        {
            if (idx < 0) { return existing; }
            var remaining = list[idx].Accounts.Where(a => !string.Equals(a, account, StringComparison.Ordinal)).ToArray();
            if (remaining.Length == 0) { list.RemoveAt(idx); }
            else { list[idx] = list[idx] with { Accounts = remaining }; }
            return [.. list];
        }

        if (idx < 0)
        {
            list.Add(new MessageReaction(emoji, [account]));
            return [.. list];
        }

        if (list[idx].Accounts.Contains(account, StringComparer.Ordinal))
        {
            return existing;
        }

        list[idx] = list[idx] with { Accounts = [.. list[idx].Accounts, account] };
        return [.. list];
    }
}
