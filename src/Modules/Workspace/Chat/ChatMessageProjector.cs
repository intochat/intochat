using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Modules.Apps;

internal static partial class ChatWorkspaceDomain
{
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
        var friendsByKey = IndexFriends(friends);
        var isPrivateSoloThread = view.TrustPosture != ThreadTrustPosture.CrossBrainShared
            && view.Kind is not (ThreadKind.DirectPerson or ThreadKind.SharedRoom);
        var superseded = CollectSupersededEntryIds(view);
        var messages = CollectSaidMessages(view, superseded, viewerAccount, friendsByKey, viewerDisplayName, viewerAvatarUrl, viewerPrincipal, viewerBrainId, isPrivateSoloThread);
        AppendFailedOrCancelledRuns(view, messages);
        return ChatMentionAndEmbedParser.ApplySubThreadHierarchy([.. messages.OrderBy(static m => m.At)]);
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
        return isPrivateSoloThread && !friendsByKey.ContainsKey(authorId);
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
        var friendsByAccount = (friends ?? []).GroupBy(static f => f.Account.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var human in view.Participants.OfType<Participant.Human>())
        {
            var account = human.Account.Value;
            members[account] = BuildHumanPresence(account, online.Contains(account), typingByAccount, now, friendsByAccount, viewerAccount, viewerDisplayName);
        }
        foreach (var account in view.PresentAccounts)
        {
            if (!members.ContainsKey(account))
            {
                members[account] = BuildHumanPresence(account, true, typingByAccount, now, friendsByAccount, viewerAccount, viewerDisplayName);
            }
        }
        foreach (var agent in view.SeatedAgents)
        {
            members[agent.AgentId] = new ChatPresenceMemberDto(agent.AgentId, agent.DisplayName, true, view.Active is not null, true, now);
        }

        return [.. members.Values.OrderByDescending(static m => m.IsAgent).ThenByDescending(static m => m.IsOnline).ThenBy(static m => m.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }

    private static Dictionary<string, Friend> IndexFriends(Friend[]? friends)
    {
        var map = new Dictionary<string, Friend>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in friends ?? [])
        {
            if (!string.IsNullOrWhiteSpace(f.Account.Value)) { map.TryAdd(f.Account.Value, f); }
            if (!string.IsNullOrWhiteSpace(f.Brain.Value)) { map.TryAdd(f.Brain.Value, f); }
        }
        return map;
    }

    private static HashSet<EntryId> CollectSupersededEntryIds(ConversationView view)
    {
        var superseded = new HashSet<EntryId>();
        if (view.Replacing is { } activeReplaced) { superseded.Add(activeReplaced); }
        foreach (var said in view.Entries.OfType<Said>())
        {
            if (said.Replaces is { } replaced) { superseded.Add(replaced); }
        }
        return superseded;
    }

    private static List<ChatMessageDto> CollectSaidMessages(
        ConversationView view, HashSet<EntryId> superseded, string? viewerAccount, IReadOnlyDictionary<string, Friend> friendsByKey,
        string? viewerDisplayName, string? viewerAvatarUrl, string? viewerPrincipal, string? viewerBrainId, bool isPrivateSoloThread)
    {
        var messages = new List<ChatMessageDto>();
        var pendingTools = new List<string>();
        foreach (var entry in view.Entries)
        {
            if (entry is Called called && !string.IsNullOrWhiteSpace(called.Tool)) { pendingTools.Add(called.Tool); continue; }
            if (entry is not Said said || superseded.Contains(said.Id)) { continue; }
            if (said.By is Participant.Human) { pendingTools.Clear(); }
            var tools = said.By is Participant.Assistant && pendingTools.Count > 0 ? pendingTools.ToArray() : null;
            if (tools is not null) { pendingTools.Clear(); }
            messages.Add(MapSaidToDto(said, tools, viewerAccount, friendsByKey, viewerDisplayName, viewerAvatarUrl, viewerPrincipal, viewerBrainId, isPrivateSoloThread));
        }
        return messages;
    }

    private static void AppendFailedOrCancelledRuns(ConversationView view, List<ChatMessageDto> messages)
    {
        var replyIdsInLog = messages.Select(static m => m.EntryId).ToHashSet(StringComparer.Ordinal);
        var leadAgent = view.SeatedAgents.FirstOrDefault(static a => a.IsLead) ?? view.SeatedAgents.FirstOrDefault();
        var defaultAgentId = leadAgent?.AgentId ?? InoAssistantDefinition.DefaultAgentId;
        var defaultAgentName = leadAgent?.DisplayName ?? "Ino";

        foreach (var run in view.Runs)
        {
            var runEntryId = EntryIds.Reply(run.RunId).Value;
            if (run.Status is not (AgentRunStatus.Failed or AgentRunStatus.Cancelled)
                || replyIdsInLog.Contains(runEntryId)
                || (string.IsNullOrWhiteSpace(run.Reply) && string.IsNullOrWhiteSpace(run.Error)))
            {
                continue;
            }
            var runTools = run.ToolCalls.Length > 0 ? run.ToolCalls.Where(static t => !string.IsNullOrWhiteSpace(t.Name)).Select(static t => t.Name).ToArray() : null;
            messages.Add(new ChatMessageDto(runEntryId, "assistant", defaultAgentId, defaultAgentName, run.Reply ?? string.Empty,
                run.EndedAt ?? run.StartedAt, run.Model?.Model, null, [], [], null, false,
                ToolNames: runTools is { Length: > 0 } ? runTools : null, ErrorText: run.Error));
        }
    }

    private static ChatMessageDto MapSaidToDto(
        Said said, string[]? toolNames, string? viewerAccount, IReadOnlyDictionary<string, Friend> friendsByAccount,
        string? viewerDisplayName, string? viewerAvatarUrl, string? viewerPrincipal, string? viewerBrainId, bool isPrivateSoloThread)
    {
        var role = said.CallSummary is not null ? "call_summary" : said.By switch { Participant.Assistant => "assistant", Participant.Human => "user", _ => "system" };
        var (authorId, authorName, isSelf, authorAvatarUrl) = ResolveAuthor(said, viewerAccount, friendsByAccount, viewerDisplayName, viewerAvatarUrl, viewerPrincipal, viewerBrainId, isPrivateSoloThread);
        var reactions = (said.Reactions ?? []).Select(static r => new ChatReactionDto(r.Emoji, r.Accounts)).ToArray();
        var (displayText, embeds) = said.Deleted ? (string.Empty, null) : ChatMentionAndEmbedParser.ExtractEmbeds(said.Text, said.Attachments);

        return new ChatMessageDto(
            said.Id.Value, role, authorId, authorName, displayText, said.At, said.Model?.Value, said.ReplyTo?.Value,
            said.Attachments ?? [], reactions, said.EditedAt, said.Deleted, said.CallSummary, said.MessageId,
            ToolNames: toolNames, IsSelf: isSelf, AuthorAvatarUrl: authorAvatarUrl)
        { GiReceipt = said.GiReceipt, Embeds = embeds };
    }

    private static (string AuthorId, string AuthorName, bool IsSelf, string? AvatarUrl) ResolveAuthor(
        Said said, string? viewerAccount, IReadOnlyDictionary<string, Friend> friendsByAccount,
        string? viewerDisplayName, string? viewerAvatarUrl, string? viewerPrincipal, string? viewerBrainId, bool isPrivateSoloThread)
    {
        if (said.By is Participant.Assistant a) { return (said.Sender?.AccountId ?? a.AgentId, said.Sender?.DisplayName ?? a.AgentId, false, null); }
        if (said.By is not Participant.Human h) { return ("system", "System", false, null); }

        var authorId = said.Sender?.AccountId ?? h.Account.Value;
        if (IsViewerAuthor(said, h, authorId, viewerAccount, viewerPrincipal, viewerBrainId, isPrivateSoloThread, friendsByAccount))
        {
            return (authorId, !string.IsNullOrWhiteSpace(viewerDisplayName) ? viewerDisplayName : (said.Sender?.DisplayName ?? "You"), true, viewerAvatarUrl);
        }
        if (friendsByAccount.TryGetValue(authorId, out var friend))
        {
            return (authorId, !string.IsNullOrWhiteSpace(friend.Name) ? friend.Name : (said.Sender?.DisplayName ?? authorId), false, friend.AvatarUrl);
        }
        var rawDisplay = said.Sender?.DisplayName;
        var name = !string.IsNullOrWhiteSpace(rawDisplay) && !string.Equals(rawDisplay, authorId, StringComparison.Ordinal)
            ? rawDisplay : (authorId.Length > 10 ? $"Friend ({authorId[..6]})" : authorId);
        return (authorId, name, false, null);
    }

    private static bool MatchesAny(string? candidate, string? a, string? b, string? c)
    {
        if (string.IsNullOrWhiteSpace(candidate)) { return false; }
        return (!string.IsNullOrWhiteSpace(a) && string.Equals(candidate, a, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(b) && string.Equals(candidate, b, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(c) && string.Equals(candidate, c, StringComparison.OrdinalIgnoreCase));
    }

    private static ChatPresenceMemberDto BuildHumanPresence(
        string account, bool isOnline, IReadOnlyDictionary<string, DateTimeOffset>? typingByAccount, DateTimeOffset now,
        Dictionary<string, Friend> friendsByAccount, string? viewerAccount, string? viewerDisplayName)
    {
        var name = !string.IsNullOrWhiteSpace(viewerAccount) && string.Equals(account, viewerAccount, StringComparison.OrdinalIgnoreCase)
            ? (!string.IsNullOrWhiteSpace(viewerDisplayName) ? viewerDisplayName : "You")
            : (friendsByAccount.TryGetValue(account, out var friend) && !string.IsNullOrWhiteSpace(friend.Name) ? friend.Name : account);
        var isTyping = typingByAccount is not null && typingByAccount.TryGetValue(account, out var at) && now - at <= TypingTtl;
        return new ChatPresenceMemberDto(account, name, isOnline, isTyping, false, isOnline ? now : null, string.Equals(account, viewerAccount, StringComparison.OrdinalIgnoreCase));
    }
}
