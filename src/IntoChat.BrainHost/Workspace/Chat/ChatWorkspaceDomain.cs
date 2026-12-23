using IntoChat.Chat;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Prompts;

namespace IntoChat.Modules.Apps;

internal static partial class ChatWorkspaceDomain
{
    public const string MainThreadId = "main";
    public static readonly TimeSpan TypingTtl = TimeSpan.FromSeconds(10);

    public static bool IsMain(string? threadId)
        => string.Equals(threadId?.Trim(), MainThreadId, StringComparison.OrdinalIgnoreCase);

    public static bool ComputeCanCall(ThreadEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return !entry.Archived && entry.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad or ThreadKind.DirectPerson or ThreadKind.SharedRoom;
    }

    public static bool ShouldClearToday(ThreadEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return !entry.Archived && !IsMain(entry.Id) && !entry.IsPinned && !entry.IsFavourite
            && string.IsNullOrWhiteSpace(entry.Folder) && entry.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad;
    }

    public static NeuronId ResolveConversationNeuronId(BrainId ownBrain, string threadId, ThreadEntry? entry)
    {
        if (entry?.Thread is { } thread) { return thread; }
        var clean = string.IsNullOrWhiteSpace(threadId) ? MainThreadId : threadId.Trim();
        return ThreadRef.TryParse(clean, out var parsed) ? parsed.ToNeuronId() : ThreadRef.Local(ownBrain, clean).ToNeuronId();
    }

    public static ChatThreadSummaryDto ToSummary(BrainId ownBrain, ThreadEntry entry, Friend[]? friends = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var isMain = IsMain(entry.Id);
        var hostBrain = entry.Thread?.Brain.Value ?? ownBrain.Value;
        var matchedFriend = entry.Kind == ThreadKind.DirectPerson && friends is { Length: > 0 }
            ? ResolveDirectThreadFriend(ownBrain, entry, friends) : null;
        var title = isMain && (string.IsNullOrWhiteSpace(entry.Title) || entry.Title is Threads.NewChat or Threads.Untitled)
            ? "Ino"
            : (matchedFriend is not null && !string.IsNullOrWhiteSpace(matchedFriend.Name) && entry.Thread is { } t && t.Brain != ownBrain
                ? matchedFriend.Name.Trim() : entry.Title);

        return new ChatThreadSummaryDto(
            entry.Id, title, entry.Kind, entry.TrustPosture, entry.UpdatedAt, entry.Preview,
            Math.Max(0, entry.UnreadCount), entry.IsPinned, entry.IsFavourite, entry.Archived,
            entry.Folder, entry.IsHost, entry.ModelChoice, hostBrain, ComputeCanCall(entry),
            entry.ActiveCallRoomId, isMain, entry.IncludeIno ?? (entry.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad),
            matchedFriend?.AvatarUrl, ActiveCallHostBrainId: entry.ActiveCallHostBrainId,
            Thread: entry.Thread is { } thread ? ThreadRef.From(thread).ToWire() : ThreadRef.Local(ownBrain, entry.Id).ToWire());
    }

    internal static Friend? ResolveDirectThreadFriend(BrainId ownBrain, ThreadEntry entry, Friend[] friends)
    {
        if (entry.Thread is { } remote && remote.Brain != ownBrain)
        {
            if (friends.FirstOrDefault(f => f.Brain == remote.Brain) is { } byBrain) { return byBrain; }
        }
        return friends.FirstOrDefault(friend =>
            string.Equals(entry.Id, $"dm-{friend.Brain.Value}", StringComparison.OrdinalIgnoreCase)
            || string.Equals(entry.Id, $"dm-{friend.Account.Value}", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(friend.Name) && string.Equals(entry.Title.Trim(), friend.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            || string.Equals(entry.Title.Trim(), friend.Account.Value, StringComparison.OrdinalIgnoreCase));
    }

    public static ChatThreadSummaryDto SynthesizeMainSummary(BrainId ownBrain, DateTimeOffset now) => new(
        MainThreadId, "Ino", ThreadKind.DirectAssistant, ThreadTrustPosture.OwnerTrusted, now, null, 0,
        true, false, false, null, true, null, ownBrain.Value, true, null, true, true,
        Thread: ThreadRef.Local(ownBrain, MainThreadId).ToWire());

    public static ChatContactDto[] BuildContacts(BrainId ownBrain, Friend[] friends, ThreadEntry[] activeEntries)
    {
        var contacts = new List<ChatContactDto>(friends.Length + 1)
        {
            new("agent:ino", InoAssistantDefinition.DefaultHandle, "Ino", true, null, ownBrain.Value, MainThreadId, true),
        };
        var directEntries = activeEntries.Where(static e => !e.Archived && e.Kind == ThreadKind.DirectPerson).ToArray();
        foreach (var friend in friends)
        {
            var dmId = ResolveDirectThreadId(ownBrain, friend, directEntries);
            var displayName = !string.IsNullOrWhiteSpace(friend.Name) ? friend.Name.Trim() : friend.Account.Value;
            var handle = friend.Account.Value.StartsWith('@') ? friend.Account.Value : "@" + friend.Account.Value;
            contacts.Add(new ChatContactDto($"person:{friend.Account.Value}", handle, displayName, false, friend.Account.Value, friend.Brain.Value, dmId, true, friend.AvatarUrl));
        }
        return [.. contacts];
    }

    public static string? ResolveDirectThreadId(BrainId ownBrain, Friend friend, ThreadEntry[] directEntries)
    {
        foreach (var entry in directEntries)
        {
            if (entry.Kind == ThreadKind.DirectPerson && entry.Thread is { } remote && remote.Brain != ownBrain && remote.Brain == friend.Brain)
            {
                return entry.Id;
            }
        }
        var brainKey = $"dm-{friend.Brain.Value}";
        var accountKey = $"dm-{friend.Account.Value}";
        return directEntries.FirstOrDefault(e => e.Kind == ThreadKind.DirectPerson
            && (string.Equals(e.Id, brainKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(e.Id, accountKey, StringComparison.OrdinalIgnoreCase)))?.Id;
    }

    public static ChatShelfDto BuildShelf(
        BrainId ownBrain, string? persistedActiveThreadId, ThreadEntry[] activeEntries, ThreadEntry[] archivedEntries,
        int pendingFriendRequestCount, ChatModelCatalogDto models, DateTimeOffset now, Friend[]? friends = null)
    {
        var activeSummaries = activeEntries.Where(static e => !e.Archived).Select(e => ToSummary(ownBrain, e, friends)).ToList();
        if (activeSummaries.All(static s => !s.IsMain)) { activeSummaries.Insert(0, SynthesizeMainSummary(ownBrain, now)); }

        var pinned = activeSummaries.Where(static s => s.IsPinned).OrderByDescending(static s => s.IsMain).ThenByDescending(static s => s.UpdatedAt).ThenBy(static s => s.Id, StringComparer.Ordinal).ToArray();
        var pinnedIds = pinned.Select(static s => s.Id).ToHashSet(StringComparer.Ordinal);
        var favourites = activeSummaries.Where(static s => s.IsFavourite).OrderByDescending(static s => s.UpdatedAt).ThenBy(static s => s.Id, StringComparer.Ordinal).ToArray();
        var favouriteIds = favourites.Select(static s => s.Id).ToHashSet(StringComparer.Ordinal);
        var today = activeSummaries.Where(s => !s.IsMain && !pinnedIds.Contains(s.Id) && !favouriteIds.Contains(s.Id) && string.IsNullOrWhiteSpace(s.Folder) && s.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad)
            .OrderByDescending(static s => s.UpdatedAt).ThenBy(static s => s.Id, StringComparer.Ordinal).ToArray();
        var friendsAndRooms = activeSummaries.Where(s => !pinnedIds.Contains(s.Id) && !favouriteIds.Contains(s.Id) && (s.IsMain || s.Kind is ThreadKind.DirectPerson or ThreadKind.SharedRoom))
            .OrderByDescending(static s => s.IsMain).ThenByDescending(static s => s.UpdatedAt).ThenBy(static s => s.Id, StringComparer.Ordinal).ToArray();
        var archived = archivedEntries.Where(static e => e.Archived).Select(e => ToSummary(ownBrain, e, friends))
            .OrderByDescending(static s => s.UpdatedAt).ThenBy(static s => s.Id, StringComparer.Ordinal).ToArray();
        var folders = activeSummaries.Where(static s => !string.IsNullOrWhiteSpace(s.Folder)).Select(static s => s.Folder!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var resolvedActive = ResolveActiveThreadId(persistedActiveThreadId, activeSummaries, archived);

        return new ChatShelfDto(resolvedActive, favourites, pinned, folders, today, friendsAndRooms, archived,
            activeSummaries.Sum(static s => s.UnreadCount), Math.Max(0, pendingFriendRequestCount), models, BuildContacts(ownBrain, friends ?? [], activeEntries));
    }

    public static ChatModelCatalogDto BuildModelCatalog(UserSettingsState? settings, ModelCard[] cards, ModelAvailability[] availability)
    {
        var availByModel = availability.GroupBy(static a => a.Model.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => (Ready: g.Any(static a => a.Ready), Reason: g.Any(static a => a.Ready) ? null : g.Select(static a => a.Reason).FirstOrDefault(static r => !string.IsNullOrWhiteSpace(r))), StringComparer.OrdinalIgnoreCase);

        var roleChat = settings?.Roles?.FirstOrDefault(static r => r.Role == ModelRole.Chat)?.Model;
        var defaultId = roleChat is { Value.Length: > 0 } rc && !string.IsNullOrWhiteSpace(rc.Value) ? rc.Value.Trim() : (!string.IsNullOrWhiteSpace(settings?.DefaultModel) ? settings.DefaultModel.Trim() : null);

        var options = cards.Where(static c => c.Can.HasFlag(Abilities.Text))
            .Select(c => BuildModelOption(c, availByModel, defaultId))
            .OrderByDescending(static o => o.IsDefault).ThenByDescending(static o => o.Ready).ThenBy(static o => o.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
        return new ChatModelCatalogDto(defaultId, options);
    }

    private static string ResolveActiveThreadId(string? persistedActiveThreadId, List<ChatThreadSummaryDto> activeSummaries, ChatThreadSummaryDto[] archived)
        => !string.IsNullOrWhiteSpace(persistedActiveThreadId)
            && (activeSummaries.Any(s => string.Equals(s.Id, persistedActiveThreadId, StringComparison.Ordinal))
                || archived.Any(s => string.Equals(s.Id, persistedActiveThreadId, StringComparison.Ordinal)))
            ? persistedActiveThreadId! : MainThreadId;

    private static ChatModelOptionDto BuildModelOption(ModelCard c, Dictionary<string, (bool Ready, string? Reason)> availByModel, string? defaultId)
    {
        var ready = availByModel.TryGetValue(c.Id.Value, out var entry) && entry.Ready;
        return new ChatModelOptionDto(
            c.Id.Value, c.Name, c.Provider.ToString(), ready, c.Where == Where.Device,
            defaultId is not null && string.Equals(c.Id.Value, defaultId, StringComparison.OrdinalIgnoreCase),
            c.Can.HasFlag(Abilities.Vision), c.Can.HasFlag(Abilities.Tools), c.Can.HasFlag(Abilities.Reasoning),
            ready ? null : entry.Reason);
    }
}
