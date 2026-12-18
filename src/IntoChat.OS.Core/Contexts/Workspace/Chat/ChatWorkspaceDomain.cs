using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Pure DDD domain rules for the headless Chat workspace: shelf partitioning,
/// <c>main</c> deduplication, <c>CanCall</c> computation, unread totals, model catalog projection,
/// and conversation message / presence projection. Zero Orleans, HTTP, or storage dependencies.
/// </summary>
internal static class ChatWorkspaceDomain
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
        return !entry.Archived
            && !IsMain(entry.Id)
            && !entry.IsPinned
            && !entry.IsFavourite
            && string.IsNullOrWhiteSpace(entry.Folder)
            && entry.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad;
    }

    public static NeuronId ResolveConversationNeuronId(BrainId ownBrain, string threadId, ThreadEntry? entry)
    {
        if (entry?.Thread is { } thread)
        {
            return thread;
        }

        var clean = string.IsNullOrWhiteSpace(threadId) ? MainThreadId : threadId.Trim();
        return ThreadRef.TryParse(clean, out var parsed)
            ? parsed.ToNeuronId()
            : ThreadRef.Local(ownBrain, clean).ToNeuronId();
    }

    public static ChatThreadSummaryDto ToSummary(
        BrainId ownBrain,
        ThreadEntry entry,
        Friend[]? friends = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var isMain = IsMain(entry.Id);
        var hostBrain = entry.Thread?.Brain.Value ?? ownBrain.Value;
        Friend? matchedFriend = null;
        if (entry.Kind == ThreadKind.DirectPerson && friends is { Length: > 0 })
        {
            matchedFriend = ResolveDirectThreadFriend(ownBrain, entry, friends);
        }

        var title = isMain && (string.IsNullOrWhiteSpace(entry.Title) || entry.Title is Threads.NewChat or Threads.Untitled)
            ? "Ino"
            : (matchedFriend is not null && !string.IsNullOrWhiteSpace(matchedFriend.Name) && entry.Thread is { } t && t.Brain != ownBrain
                ? matchedFriend.Name.Trim()
                : entry.Title);

        return new ChatThreadSummaryDto(
            Id: entry.Id,
            Title: title,
            Kind: entry.Kind,
            TrustPosture: entry.TrustPosture,
            UpdatedAt: entry.UpdatedAt,
            Preview: entry.Preview,
            UnreadCount: Math.Max(0, entry.UnreadCount),
            IsPinned: entry.IsPinned,
            IsFavourite: entry.IsFavourite,
            Archived: entry.Archived,
            Folder: entry.Folder,
            IsHost: entry.IsHost,
            ModelChoice: entry.ModelChoice,
            HostBrainId: hostBrain,
            CanCall: ComputeCanCall(entry),
            ActiveCallRoomId: entry.ActiveCallRoomId,
            IsMain: isMain,
            IncludeIno: entry.IncludeIno ?? (entry.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad),
            AvatarUrl: matchedFriend?.AvatarUrl,
            ActiveCallHostBrainId: entry.ActiveCallHostBrainId,
            Thread: entry.Thread is { } thread
                ? ThreadRef.From(thread).ToWire()
                : ThreadRef.Local(ownBrain, entry.Id).ToWire());
    }

    internal static Friend? ResolveDirectThreadFriend(BrainId ownBrain, ThreadEntry entry, Friend[] friends)
    {
        if (entry.Thread is { } remote && remote.Brain != ownBrain)
        {
            var byBrain = friends.FirstOrDefault(f => f.Brain == remote.Brain);
            if (byBrain is not null) { return byBrain; }
        }

        foreach (var friend in friends)
        {
            if (string.Equals(entry.Id, $"dm-{friend.Brain.Value}", StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.Id, $"dm-{friend.Account.Value}", StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(friend.Name) && string.Equals(entry.Title.Trim(), friend.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                || string.Equals(entry.Title.Trim(), friend.Account.Value, StringComparison.OrdinalIgnoreCase))
            {
                return friend;
            }
        }

        return null;
    }

    public static ChatThreadSummaryDto SynthesizeMainSummary(
        BrainId ownBrain,
        DateTimeOffset now)
        => new(
            Id: MainThreadId,
            Title: "Ino",
            Kind: ThreadKind.DirectAssistant,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            UpdatedAt: now,
            Preview: null,
            UnreadCount: 0,
            IsPinned: true,
            IsFavourite: false,
            Archived: false,
            Folder: null,
            IsHost: true,
            ModelChoice: null,
            HostBrainId: ownBrain.Value,
            CanCall: true,
            ActiveCallRoomId: null,
            IsMain: true,
            IncludeIno: true,
            Thread: ThreadRef.Local(ownBrain, MainThreadId).ToWire());

    public static ChatContactDto[] BuildContacts(
        BrainId ownBrain,
        Friend[] friends,
        ThreadEntry[] activeEntries)
    {
        var contacts = new List<ChatContactDto>(friends.Length + 1)
        {
            new(
                ContactId: "agent:ino",
                Handle: InoAssistantDefinition.DefaultHandle,
                DisplayName: "Ino",
                IsAgent: true,
                Account: null,
                BrainId: ownBrain.Value,
                DirectThreadId: MainThreadId,
                CanCall: true),
        };

        var directEntries = activeEntries.Where(static e => !e.Archived && e.Kind == ThreadKind.DirectPerson).ToArray();
        foreach (var friend in friends)
        {
            var dmId = FriendsDomain.ResolveDirectThreadId(ownBrain, friend, directEntries);
            var displayName = !string.IsNullOrWhiteSpace(friend.Name) ? friend.Name.Trim() : friend.Account.Value;
            var handle = friend.Account.Value.StartsWith('@') ? friend.Account.Value : "@" + friend.Account.Value;
            contacts.Add(new ChatContactDto(
                ContactId: $"person:{friend.Account.Value}",
                Handle: handle,
                DisplayName: displayName,
                IsAgent: false,
                Account: friend.Account.Value,
                BrainId: friend.Brain.Value,
                DirectThreadId: dmId,
                CanCall: true,
                AvatarUrl: friend.AvatarUrl));
        }

        return [.. contacts];
    }

    public static ChatShelfDto BuildShelf(
        BrainId ownBrain,
        string? persistedActiveThreadId,
        ThreadEntry[] activeEntries,
        ThreadEntry[] archivedEntries,
        int pendingFriendRequestCount,
        ChatModelCatalogDto models,
        DateTimeOffset now,
        Friend[]? friends = null)
    {
        var activeSummaries = activeEntries
            .Where(static e => !e.Archived)
            .Select(e => ToSummary(ownBrain, e, friends))
            .ToList();

        var mainSummary = activeSummaries.FirstOrDefault(static s => s.IsMain);
        if (mainSummary is null)
        {
            mainSummary = SynthesizeMainSummary(ownBrain, now);
            activeSummaries.Insert(0, mainSummary);
        }

        var pinned = activeSummaries
            .Where(static s => s.IsPinned)
            .OrderByDescending(static s => s.IsMain)
            .ThenByDescending(static s => s.UpdatedAt)
            .ThenBy(static s => s.Id, StringComparer.Ordinal)
            .ToArray();

        var pinnedIds = pinned.Select(static s => s.Id).ToHashSet(StringComparer.Ordinal);

        var favourites = activeSummaries
            .Where(static s => s.IsFavourite)
            .OrderByDescending(static s => s.UpdatedAt)
            .ThenBy(static s => s.Id, StringComparer.Ordinal)
            .ToArray();

        var favouriteIds = favourites.Select(static s => s.Id).ToHashSet(StringComparer.Ordinal);

        var today = activeSummaries
            .Where(s => !s.IsMain
                && !pinnedIds.Contains(s.Id)
                && !favouriteIds.Contains(s.Id)
                && string.IsNullOrWhiteSpace(s.Folder)
                && s.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad)
            .OrderByDescending(static s => s.UpdatedAt)
            .ThenBy(static s => s.Id, StringComparer.Ordinal)
            .ToArray();

        var friendsAndRooms = activeSummaries
            .Where(s => !pinnedIds.Contains(s.Id)
                && !favouriteIds.Contains(s.Id)
                && (s.IsMain || s.Kind is ThreadKind.DirectPerson or ThreadKind.SharedRoom))
            .OrderByDescending(static s => s.IsMain)
            .ThenByDescending(static s => s.UpdatedAt)
            .ThenBy(static s => s.Id, StringComparer.Ordinal)
            .ToArray();

        var archived = archivedEntries
            .Where(static e => e.Archived)
            .Select(e => ToSummary(ownBrain, e, friends))
            .OrderByDescending(static s => s.UpdatedAt)
            .ThenBy(static s => s.Id, StringComparer.Ordinal)
            .ToArray();

        var folders = activeSummaries
            .Where(static s => !string.IsNullOrWhiteSpace(s.Folder))
            .Select(static s => s.Folder!)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var totalUnread = activeSummaries.Sum(static s => s.UnreadCount);

        var resolvedActive = !string.IsNullOrWhiteSpace(persistedActiveThreadId)
            && (activeSummaries.Any(s => string.Equals(s.Id, persistedActiveThreadId, StringComparison.Ordinal))
                || archived.Any(s => string.Equals(s.Id, persistedActiveThreadId, StringComparison.Ordinal)))
            ? persistedActiveThreadId!
            : MainThreadId;

        var contacts = BuildContacts(ownBrain, friends ?? [], activeEntries);

        return new ChatShelfDto(
            ActiveThreadId: resolvedActive,
            Favourites: favourites,
            Pinned: pinned,
            Folders: folders,
            Today: today,
            FriendsAndRooms: friendsAndRooms,
            Archived: archived,
            TotalUnread: totalUnread,
            PendingFriendRequestCount: Math.Max(0, pendingFriendRequestCount),
            Models: models,
            Contacts: contacts);
    }

    public static ChatModelCatalogDto BuildModelCatalog(
        UserSettingsState? settings,
        ModelCard[] cards,
        ModelAvailability[] availability)
    {
        var availByModel = availability
            .GroupBy(static a => a.Model.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                static g => g.Key,
                static g =>
                {
                    var ready = g.Any(static a => a.Ready);
                    var reason = ready ? null : g.Select(static a => a.Reason).FirstOrDefault(static r => !string.IsNullOrWhiteSpace(r));
                    return (Ready: ready, Reason: reason);
                },
                StringComparer.OrdinalIgnoreCase);

        var roleChat = settings?.Roles?.FirstOrDefault(static r => r.Role == ModelRole.Chat)?.Model;
        var defaultId = roleChat is { Value.Length: > 0 } rc && !string.IsNullOrWhiteSpace(rc.Value)
            ? rc.Value.Trim()
            : (!string.IsNullOrWhiteSpace(settings?.DefaultModel) ? settings.DefaultModel.Trim() : null);

        var options = cards
            .Where(static c => c.Can.HasFlag(Abilities.Text))
            .Select(c =>
            {
                var hasEntry = availByModel.TryGetValue(c.Id.Value, out var entry);
                var ready = hasEntry && entry.Ready;
                var reason = ready ? null : entry.Reason;
                var isDefault = defaultId is not null && string.Equals(c.Id.Value, defaultId, StringComparison.OrdinalIgnoreCase);
                return new ChatModelOptionDto(
                    Id: c.Id.Value,
                    DisplayName: c.Name,
                    Provider: c.Provider.ToString(),
                    Ready: ready,
                    IsLocal: c.Where == Where.Device,
                    IsDefault: isDefault,
                    SupportsVision: c.Can.HasFlag(Abilities.Vision),
                    SupportsTools: c.Can.HasFlag(Abilities.Tools),
                    SupportsReasoning: c.Can.HasFlag(Abilities.Reasoning),
                    Reason: reason);
            })
            .OrderByDescending(static o => o.IsDefault)
            .ThenByDescending(static o => o.Ready)
            .ThenBy(static o => o.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new ChatModelCatalogDto(defaultId, options);
    }

    public static ChatMessageDto[] ProjectMessages(
        ConversationView view,
        string? viewerAccount = null,
        Friend[]? friends = null,
        string? viewerDisplayName = null,
        string? viewerAvatarUrl = null,
        string? viewerPrincipal = null,
        string? viewerBrainId = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        var friendsByKey = new Dictionary<string, Friend>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in friends ?? [])
        {
            if (!string.IsNullOrWhiteSpace(f.Account.Value)) { friendsByKey.TryAdd(f.Account.Value, f); }
            if (!string.IsNullOrWhiteSpace(f.Brain.Value)) { friendsByKey.TryAdd(f.Brain.Value, f); }
        }
        var isPrivateSoloThread = view.TrustPosture != ThreadTrustPosture.CrossBrainShared
            && view.Kind is not (ThreadKind.DirectPerson or ThreadKind.SharedRoom);
        var superseded = new HashSet<EntryId>();
        if (view.Replacing is { } activeReplaced)
        {
            superseded.Add(activeReplaced);
        }
        foreach (var said in view.Entries.OfType<Said>())
        {
            if (said.Replaces is { } replaced)
            {
                superseded.Add(replaced);
            }
        }

        var messages = new List<ChatMessageDto>();
        var pendingTools = new List<string>();
        foreach (var entry in view.Entries)
        {
            switch (entry)
            {
                case Called called when !string.IsNullOrWhiteSpace(called.Tool):
                    pendingTools.Add(called.Tool);
                    break;

                case Said said when !superseded.Contains(said.Id):
                    if (said.By is Participant.Human)
                    {
                        pendingTools.Clear();
                    }
                    var tools = said.By is Participant.Assistant && pendingTools.Count > 0
                        ? pendingTools.ToArray()
                        : null;
                    if (tools is not null)
                    {
                        pendingTools.Clear();
                    }
                    messages.Add(MapSaidToDto(
                        said,
                        tools,
                        viewerAccount,
                        friendsByKey,
                        viewerDisplayName,
                        viewerAvatarUrl,
                        viewerPrincipal,
                        viewerBrainId,
                        isPrivateSoloThread));
                    break;
            }
        }

        var replyIdsInLog = messages.Select(static m => m.EntryId).ToHashSet(StringComparer.Ordinal);
        var leadAgent = view.SeatedAgents.FirstOrDefault(static a => a.IsLead) ?? view.SeatedAgents.FirstOrDefault();
        var defaultAgentId = leadAgent?.AgentId ?? InoAssistantDefinition.DefaultAgentId;
        var defaultAgentName = leadAgent?.DisplayName ?? "Ino";

        foreach (var run in view.Runs)
        {
            var runEntryId = EntryIds.Reply(run.RunId).Value;
            if (run.Status is AgentRunStatus.Failed or AgentRunStatus.Cancelled
                && !replyIdsInLog.Contains(runEntryId)
                && (!string.IsNullOrWhiteSpace(run.Reply) || !string.IsNullOrWhiteSpace(run.Error)))
            {
                var runTools = run.ToolCalls.Length > 0
                    ? run.ToolCalls.Where(static t => !string.IsNullOrWhiteSpace(t.Name)).Select(static t => t.Name).ToArray()
                    : null;
                messages.Add(new ChatMessageDto(
                    EntryId: runEntryId,
                    Role: "assistant",
                    AuthorId: defaultAgentId,
                    AuthorName: defaultAgentName,
                    Text: run.Reply ?? string.Empty,
                    At: run.EndedAt ?? run.StartedAt,
                    ModelId: run.Model?.Model,
                    ReplyToEntryId: null,
                    Attachments: [],
                    Reactions: [],
                    EditedAt: null,
                    Deleted: false,
                    ToolNames: runTools is { Length: > 0 } ? runTools : null,
                    ErrorText: run.Error));
            }
        }

        return ChatMentionAndEmbedParser.ApplySubThreadHierarchy([.. messages.OrderBy(static m => m.At)]);
    }

    private static ChatMessageDto MapSaidToDto(
        Said said,
        string[]? toolNames,
        string? viewerAccount,
        IReadOnlyDictionary<string, Friend> friendsByAccount,
        string? viewerDisplayName,
        string? viewerAvatarUrl,
        string? viewerPrincipal,
        string? viewerBrainId,
        bool isPrivateSoloThread)
    {
        var role = said.CallSummary is not null
            ? "call_summary"
            : said.By switch
            {
                Participant.Assistant => "assistant",
                Participant.Human => "user",
                _ => "system",
            };

        var isSelf = false;
        string? authorAvatarUrl = null;
        string authorId;
        string authorName;

        if (said.By is Participant.Human h)
        {
            authorId = said.Sender?.AccountId ?? h.Account.Value;
            isSelf = IsViewerAuthor(said, h, authorId, viewerAccount, viewerPrincipal, viewerBrainId, isPrivateSoloThread, friendsByAccount);

            if (isSelf)
            {
                authorName = !string.IsNullOrWhiteSpace(viewerDisplayName)
                    ? viewerDisplayName
                    : (said.Sender?.DisplayName ?? "You");
                authorAvatarUrl = viewerAvatarUrl;
            }
            else if (friendsByAccount.TryGetValue(authorId, out var friend))
            {
                authorName = !string.IsNullOrWhiteSpace(friend.Name) ? friend.Name : (said.Sender?.DisplayName ?? authorId);
                authorAvatarUrl = friend.AvatarUrl;
            }
            else
            {
                var rawDisplay = said.Sender?.DisplayName;
                authorName = !string.IsNullOrWhiteSpace(rawDisplay) && !string.Equals(rawDisplay, authorId, StringComparison.Ordinal)
                    ? rawDisplay
                    : (authorId.Length > 10 ? $"Friend ({authorId[..6]})" : authorId);
            }
        }
        else if (said.By is Participant.Assistant a)
        {
            authorId = said.Sender?.AccountId ?? a.AgentId;
            authorName = said.Sender?.DisplayName ?? a.AgentId;
        }
        else
        {
            authorId = "system";
            authorName = "System";
        }

        var reactions = (said.Reactions ?? [])
            .Select(static r => new ChatReactionDto(r.Emoji, r.Accounts))
            .ToArray();
        var (displayText, embeds) = said.Deleted
            ? (string.Empty, null)
            : ChatMentionAndEmbedParser.ExtractEmbeds(said.Text, said.Attachments);

        return new ChatMessageDto(
            EntryId: said.Id.Value,
            Role: role,
            AuthorId: authorId,
            AuthorName: authorName,
            Text: displayText,
            At: said.At,
            ModelId: said.Model?.Value,
            ReplyToEntryId: said.ReplyTo?.Value,
            Attachments: said.Attachments ?? [],
            Reactions: reactions,
            EditedAt: said.EditedAt,
            Deleted: said.Deleted,
            CallSummary: said.CallSummary,
            ClientMessageId: said.MessageId,
            ToolNames: toolNames,
            IsSelf: isSelf,
            AuthorAvatarUrl: authorAvatarUrl)
        {
            GiReceipt = said.GiReceipt,
            Embeds = embeds,
        };
    }

    internal static bool IsViewerAuthor(
        Said said,
        Participant.Human human,
        string authorId,
        string? viewerAccount,
        string? viewerPrincipal,
        string? viewerBrainId,
        bool isPrivateSoloThread,
        IReadOnlyDictionary<string, Friend> friendsByKey)
    {
        if (said.Sender is { Kind: DigitalBrain.UI.SenderKind.Self }) { return true; }
        if (MatchesAny(authorId, viewerAccount, viewerPrincipal, viewerBrainId)
            || MatchesAny(human.Account.Value, viewerAccount, viewerPrincipal, viewerBrainId))
        {
            return true;
        }
        // In a private non-shared brain thread (e.g. a Day-0 guest brain claimed in-place into a durable account),
        // any human message not authored by a known external friend was authored by the brain's owner.
        return isPrivateSoloThread && !friendsByKey.ContainsKey(authorId);
    }

    private static bool MatchesAny(string? candidate, string? a, string? b, string? c)
    {
        if (string.IsNullOrWhiteSpace(candidate)) { return false; }
        return (!string.IsNullOrWhiteSpace(a) && string.Equals(candidate, a, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(b) && string.Equals(candidate, b, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(c) && string.Equals(candidate, c, StringComparison.OrdinalIgnoreCase));
    }

    public static ChatPresenceMemberDto[] ProjectPresence(
        ConversationView view,
        IReadOnlyDictionary<string, DateTimeOffset>? typingByAccount,
        DateTimeOffset now,
        Friend[]? friends = null,
        string? viewerAccount = null,
        string? viewerDisplayName = null)
    {
        ArgumentNullException.ThrowIfNull(view);
        var online = view.PresentAccounts.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var members = new Dictionary<string, ChatPresenceMemberDto>(StringComparer.OrdinalIgnoreCase);
        var friendsByAccount = (friends ?? [])
            .GroupBy(static f => f.Account.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);

        string ResolveName(string account)
        {
            if (!string.IsNullOrWhiteSpace(viewerAccount) && string.Equals(account, viewerAccount, StringComparison.OrdinalIgnoreCase))
            {
                return !string.IsNullOrWhiteSpace(viewerDisplayName) ? viewerDisplayName : "You";
            }
            if (friendsByAccount.TryGetValue(account, out var friend) && !string.IsNullOrWhiteSpace(friend.Name))
            {
                return friend.Name;
            }
            return account;
        }

        bool IsTyping(string account)
            => typingByAccount is not null
                && typingByAccount.TryGetValue(account, out var at)
                && now - at <= TypingTtl;

        foreach (var human in view.Participants.OfType<Participant.Human>())
        {
            var account = human.Account.Value;
            members[account] = new ChatPresenceMemberDto(
                Account: account,
                DisplayName: ResolveName(account),
                IsOnline: online.Contains(account),
                IsTyping: IsTyping(account),
                IsAgent: false,
                LastSeenAt: online.Contains(account) ? now : null,
                IsSelf: string.Equals(account, viewerAccount, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var account in view.PresentAccounts)
        {
            if (!members.ContainsKey(account))
            {
                members[account] = new ChatPresenceMemberDto(
                    Account: account,
                    DisplayName: ResolveName(account),
                    IsOnline: true,
                    IsTyping: IsTyping(account),
                    IsAgent: false,
                    LastSeenAt: now,
                    IsSelf: string.Equals(account, viewerAccount, StringComparison.OrdinalIgnoreCase));
            }
        }

        foreach (var agent in view.SeatedAgents)
        {
            members[agent.AgentId] = new ChatPresenceMemberDto(
                Account: agent.AgentId,
                DisplayName: agent.DisplayName,
                IsOnline: true,
                IsTyping: view.Active is not null,
                IsAgent: true,
                LastSeenAt: now);
        }

        return [.. members.Values
            .OrderByDescending(static m => m.IsAgent)
            .ThenByDescending(static m => m.IsOnline)
            .ThenBy(static m => m.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }
}
