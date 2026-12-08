using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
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
        if (NeuronId.TryParse(clean, out var parsed))
        {
            return parsed;
        }

        var key = clean.StartsWith("conversations/", StringComparison.Ordinal) ? clean : "conversations/" + clean;
        return new NeuronId(ownBrain, IConversation.Type, key);
    }

    public static ChatThreadSummaryDto ToSummary(
        BrainId ownBrain,
        ThreadEntry entry,
        string? activeCallRoomId = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var isMain = IsMain(entry.Id);
        var hostBrain = entry.Thread?.Brain.Value ?? ownBrain.Value;
        return new ChatThreadSummaryDto(
            Id: entry.Id,
            Title: isMain && (string.IsNullOrWhiteSpace(entry.Title) || entry.Title is Threads.NewChat or Threads.Untitled)
                ? "Ino"
                : entry.Title,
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
            ActiveCallRoomId: activeCallRoomId,
            IsMain: isMain,
            IncludeIno: entry.IncludeIno ?? (entry.Kind is ThreadKind.DirectAssistant or ThreadKind.Squad));
    }

    public static ChatThreadSummaryDto SynthesizeMainSummary(
        BrainId ownBrain,
        DateTimeOffset now,
        string? activeCallRoomId = null)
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
            ActiveCallRoomId: activeCallRoomId,
            IsMain: true,
            IncludeIno: true);

    public static ChatContactDto[] BuildContacts(
        BrainId ownBrain,
        Friend[] friends,
        ThreadEntry[] activeEntries)
    {
        var contacts = new List<ChatContactDto>(friends.Length + 1)
        {
            new(
                ContactId: "agent:ino",
                Handle: ChatAssistantDefinition.DefaultHandle,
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
                CanCall: true));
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
        IReadOnlyDictionary<string, string>? activeCallRooms,
        DateTimeOffset now,
        Friend[]? friends = null)
    {
        string? CallRoomFor(string id)
            => activeCallRooms is not null && activeCallRooms.TryGetValue(id, out var roomId) ? roomId : null;

        var activeSummaries = activeEntries
            .Where(static e => !e.Archived)
            .Select(e => ToSummary(ownBrain, e, CallRoomFor(e.Id)))
            .ToList();

        var mainSummary = activeSummaries.FirstOrDefault(static s => s.IsMain);
        if (mainSummary is null)
        {
            mainSummary = SynthesizeMainSummary(ownBrain, now, CallRoomFor(MainThreadId));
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
            .Select(e => ToSummary(ownBrain, e, activeCallRoomId: null))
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

    public static ChatMessageDto[] ProjectMessages(ConversationView view)
    {
        ArgumentNullException.ThrowIfNull(view);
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
                    messages.Add(MapSaidToDto(said, tools));
                    break;
            }
        }

        var replyIdsInLog = messages.Select(static m => m.EntryId).ToHashSet(StringComparer.Ordinal);
        var leadAgent = view.SeatedAgents.FirstOrDefault(static a => a.IsLead) ?? view.SeatedAgents.FirstOrDefault();
        var defaultAgentId = leadAgent?.AgentId ?? ChatAssistantDefinition.DefaultAgentId;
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

        return [.. messages.OrderBy(static m => m.At)];
    }

    private static ChatMessageDto MapSaidToDto(Said said, string[]? toolNames)
    {
        var role = said.CallSummary is not null
            ? "call_summary"
            : said.By switch
            {
                Participant.Assistant => "assistant",
                Participant.Human => "user",
                _ => "system",
            };

        var (authorId, authorName) = said.By switch
        {
            Participant.Human h => (said.Sender?.AccountId ?? h.Account.Value, said.Sender?.DisplayName ?? h.Account.Value),
            Participant.Assistant a => (said.Sender?.AccountId ?? a.AgentId, said.Sender?.DisplayName ?? a.AgentId),
            _ => ("system", "System"),
        };

        var reactions = (said.Reactions ?? [])
            .Select(static r => new ChatReactionDto(r.Emoji, r.Accounts))
            .ToArray();

        return new ChatMessageDto(
            EntryId: said.Id.Value,
            Role: role,
            AuthorId: authorId,
            AuthorName: authorName,
            Text: said.Deleted ? string.Empty : said.Text,
            At: said.At,
            ModelId: said.Model?.Value,
            ReplyToEntryId: said.ReplyTo?.Value,
            Attachments: said.Attachments ?? [],
            Reactions: reactions,
            EditedAt: said.EditedAt,
            Deleted: said.Deleted,
            CallSummary: said.CallSummary,
            ClientMessageId: said.MessageId,
            ToolNames: toolNames);
    }

    public static ChatPresenceMemberDto[] ProjectPresence(
        ConversationView view,
        IReadOnlyDictionary<string, DateTimeOffset>? typingByAccount,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(view);
        var online = view.PresentAccounts.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var members = new Dictionary<string, ChatPresenceMemberDto>(StringComparer.OrdinalIgnoreCase);

        bool IsTyping(string account)
            => typingByAccount is not null
                && typingByAccount.TryGetValue(account, out var at)
                && now - at <= TypingTtl;

        foreach (var human in view.Participants.OfType<Participant.Human>())
        {
            var account = human.Account.Value;
            members[account] = new ChatPresenceMemberDto(
                Account: account,
                DisplayName: account,
                IsOnline: online.Contains(account),
                IsTyping: IsTyping(account),
                IsAgent: false,
                LastSeenAt: online.Contains(account) ? now : null);
        }

        foreach (var account in view.PresentAccounts)
        {
            if (!members.ContainsKey(account))
            {
                members[account] = new ChatPresenceMemberDto(
                    Account: account,
                    DisplayName: account,
                    IsOnline: true,
                    IsTyping: IsTyping(account),
                    IsAgent: false,
                    LastSeenAt: now);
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
