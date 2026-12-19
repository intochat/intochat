using DigitalBrain;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.Apps;

internal static class FriendsDirectThreadResolver
{
    public static string? Resolve(BrainId ownBrain, Friend friend, ThreadEntry[] directEntries, string? friendHandle)
    {
        if (directEntries.Length == 0) { return null; }
        return MatchLinkedThread(friend, directEntries)
            ?? MatchRemoteThread(ownBrain, friend, directEntries)
            ?? MatchLegacyIdThread(friend, directEntries)
            ?? MatchTitleThread(friend, directEntries, friendHandle);
    }

    private static string? MatchLinkedThread(Friend friend, ThreadEntry[] entries)
    {
        if (string.IsNullOrWhiteSpace(friend.DirectThread) || !ThreadRef.TryParse(friend.DirectThread, out var linked)) { return null; }
        var linkedNeuron = linked.ToNeuronId();
        foreach (var entry in entries)
        {
            if (entry.Kind != ThreadKind.DirectPerson) { continue; }
            if ((entry.Thread is { } thread && thread == linkedNeuron)
                || (entry.Thread is null && string.Equals(entry.Id, linked.ShortKey, StringComparison.Ordinal)))
            {
                return entry.Id;
            }
        }
        return null;
    }

    private static string? MatchRemoteThread(BrainId ownBrain, Friend friend, ThreadEntry[] entries)
    {
        foreach (var entry in entries)
        {
            if (entry.Kind == ThreadKind.DirectPerson && entry.Thread is { } remote && remote.Brain != ownBrain && remote.Brain == friend.Brain)
            {
                return entry.Id;
            }
        }
        return null;
    }

    private static string? MatchLegacyIdThread(Friend friend, ThreadEntry[] entries)
    {
        var brainDmKey = $"dm-{friend.Brain.Value}";
        var accountDmKey = $"dm-{friend.Account.Value}";
        foreach (var entry in entries)
        {
            if (entry.Kind != ThreadKind.DirectPerson) { continue; }
            if (string.Equals(entry.Id, brainDmKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.Id, accountDmKey, StringComparison.OrdinalIgnoreCase))
            {
                return entry.Id;
            }
        }
        return null;
    }

    private static string? MatchTitleThread(Friend friend, ThreadEntry[] entries, string? friendHandle)
    {
        foreach (var entry in entries)
        {
            if (entry.Kind != ThreadKind.DirectPerson) { continue; }
            var title = entry.Title.Trim();
            if ((!string.IsNullOrWhiteSpace(friend.Name) && string.Equals(title, friend.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                || string.Equals(title, friend.Account.Value, StringComparison.OrdinalIgnoreCase)
                || string.Equals(title, "@" + friend.Account.Value, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(friendHandle)
                    && (string.Equals(title, friendHandle, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(title, "@" + friendHandle, StringComparison.OrdinalIgnoreCase))))
            {
                return entry.Id;
            }
        }
        return null;
    }
}
