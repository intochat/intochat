using IntoChat.Chat;
using IntoChat.Chat.Contracts;

namespace IntoChat.Modules.Apps;

internal sealed partial class ChatShelfNeuron
{
    public async Task<ChatThreadSummaryDto> CreateSessionAsync(string title, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ct.ThrowIfCancellationRequested();

        var threadId = $"t-{Guid.NewGuid():N}";
        var conversationId = new NeuronId(Id.Brain, IConversation.TypeName, threadId);
        var entry = new ThreadEntry(
            Id: threadId,
            Title: title.Trim(),
            UpdatedAt: Clock.GetUtcNow(),
            Archived: false,
            ModelChoice: null,
            Thread: conversationId,
            TrustPosture: ThreadTrustPosture.OwnerTrusted,
            Kind: ThreadKind.DirectAssistant,
            IsHost: true,
            IncludeIno: true);

        var next = State with
        {
            Revision = State.Revision + 1,
            ActiveThreadId = threadId,
            Entries = [.. State.Entries, entry],
        };
        await Save(next, new ChatShelfChanged("session-created", threadId)).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(Id.Brain, entry);
    }

    public async Task<ChatThreadSummaryDto> CreateDmAsync(string friendAccount, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(friendAccount);
        ct.ThrowIfCancellationRequested();

        var cleanAccount = friendAccount.Trim();
        var threadId = $"dm-{cleanAccount}";
        var existing = FindEntry(threadId);
        if (existing is not null)
        {
            await Store(State with { ActiveThreadId = threadId }).ConfigureAwait(true);
            return ChatWorkspaceDomain.ToSummary(Id.Brain, existing);
        }

        var entry = new ThreadEntry(
            Id: threadId,
            Title: cleanAccount,
            UpdatedAt: Clock.GetUtcNow(),
            Archived: false,
            ModelChoice: null,
            Thread: new NeuronId(Id.Brain, IConversation.TypeName, threadId),
            TrustPosture: ThreadTrustPosture.CrossBrainShared,
            Kind: ThreadKind.DirectPerson,
            IsHost: true,
            IncludeIno: false);

        var members = new Dictionary<string, string[]>(State.RoomMembers, StringComparer.Ordinal)
        {
            [threadId] = [cleanAccount],
        };
        var next = State with
        {
            Revision = State.Revision + 1,
            ActiveThreadId = threadId,
            Entries = [.. State.Entries, entry],
            RoomMembers = members,
        };
        await Save(next, new ChatShelfChanged("dm-created", threadId)).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(Id.Brain, entry);
    }

    public async Task<ChatThreadSummaryDto> CreateRoomAsync(
        string title,
        string[] friendAccounts,
        bool includeAssistant = true,
        string? threadKey = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ct.ThrowIfCancellationRequested();

        var threadId = string.IsNullOrWhiteSpace(threadKey) ? $"room-{Guid.NewGuid():N}" : threadKey.Trim();
        var entry = new ThreadEntry(
            Id: threadId,
            Title: title.Trim(),
            UpdatedAt: Clock.GetUtcNow(),
            Archived: false,
            ModelChoice: null,
            Thread: new NeuronId(Id.Brain, IConversation.TypeName, threadId),
            TrustPosture: ThreadTrustPosture.CrossBrainShared,
            Kind: ThreadKind.SharedRoom,
            IsHost: true,
            IncludeIno: includeAssistant);

        var cleanAccounts = (friendAccounts ?? [])
            .Where(static a => !string.IsNullOrWhiteSpace(a))
            .Select(static a => a.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var members = new Dictionary<string, string[]>(State.RoomMembers, StringComparer.Ordinal)
        {
            [threadId] = cleanAccounts,
        };
        var next = State with
        {
            Revision = State.Revision + 1,
            ActiveThreadId = threadId,
            Entries = [.. State.Entries, entry],
            RoomMembers = members,
        };
        await Save(next, new ChatShelfChanged("room-created", threadId)).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(Id.Brain, entry);
    }

    public async Task<ChatThreadSummaryDto> ConfigureThreadAsync(
        string threadId,
        int posture,
        int kind,
        string? title = null,
        string? leadAgentId = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (existing, index) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);
        var updated = existing with
        {
            TrustPosture = (ThreadTrustPosture)posture,
            Kind = (ThreadKind)kind,
            Title = string.IsNullOrWhiteSpace(title) ? existing.Title : title.Trim(),
            UpdatedAt = Clock.GetUtcNow(),
        };
        _ = leadAgentId;

        var entries = (ThreadEntry[])State.Entries.Clone();
        entries[index] = updated;
        await Save(State with { Revision = State.Revision + 1, Entries = entries }, new ChatShelfChanged("thread-configured", updated.Id)).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(Id.Brain, updated);
    }

    public async Task<ChatAck> InviteMembersAsync(
        string threadId,
        string[] accounts,
        string? explicitFriendBrain = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var (existing, _) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);
        _ = explicitFriendBrain;

        var current = State.RoomMembers.TryGetValue(existing.Id, out var list) ? list : [];
        var merged = current.Concat((accounts ?? []).Where(static a => !string.IsNullOrWhiteSpace(a)).Select(static a => a.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var members = new Dictionary<string, string[]>(State.RoomMembers, StringComparer.Ordinal) { [existing.Id] = merged };
        var nextRev = State.Revision + 1;
        await Save(State with { Revision = nextRev, RoomMembers = members }, new ChatShelfChanged("members-invited", existing.Id)).ConfigureAwait(true);
        return new ChatAck(existing.Id, nextRev, merged.Length, ChatWorkspaceDomain.ToSummary(Id.Brain, existing));
    }

    public async Task<ChatAck> RemoveMemberAsync(string threadId, string account, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ct.ThrowIfCancellationRequested();
        var (existing, _) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);

        var current = State.RoomMembers.TryGetValue(existing.Id, out var list) ? list : [];
        var remaining = current.Where(a => !string.Equals(a, account.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        var members = new Dictionary<string, string[]>(State.RoomMembers, StringComparer.Ordinal) { [existing.Id] = remaining };
        var nextRev = State.Revision + 1;
        await Save(State with { Revision = nextRev, RoomMembers = members }, new ChatShelfChanged("member-removed", existing.Id)).ConfigureAwait(true);
        return new ChatAck(existing.Id, nextRev, remaining.Length, ChatWorkspaceDomain.ToSummary(Id.Brain, existing));
    }

    public async Task<ChatAck> ManageThreadAsync(
        string threadId,
        int action,
        string? value = null,
        bool flag = false,
        long revision = 0,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = revision;
        var parsedAction = (ChatThreadAction)action;
        if (parsedAction == ChatThreadAction.ClearToday)
        {
            var archivedCount = 0;
            var cleared = State.Entries.Select(e =>
            {
                if (!ChatWorkspaceDomain.ShouldClearToday(e)) { return e; }
                archivedCount++;
                return e with { Archived = true, UpdatedAt = Clock.GetUtcNow() };
            }).ToArray();
            var clearRev = State.Revision + 1;
            await Save(State with { Revision = clearRev, Entries = cleared }, new ChatShelfChanged("cleared-today", ChatWorkspaceDomain.MainThreadId)).ConfigureAwait(true);
            return new ChatAck(ChatWorkspaceDomain.MainThreadId, clearRev, archivedCount);
        }

        var (existing, index) = await EnsureThreadEntryAsync(threadId).ConfigureAwait(true);
        var updated = parsedAction switch
        {
            ChatThreadAction.Rename when !string.IsNullOrWhiteSpace(value) => existing with { Title = value.Trim(), UpdatedAt = Clock.GetUtcNow() },
            ChatThreadAction.Archive => existing with { Archived = true, UpdatedAt = Clock.GetUtcNow() },
            ChatThreadAction.Restore => existing with { Archived = false, UpdatedAt = Clock.GetUtcNow() },
            ChatThreadAction.SetFavourite => existing with { IsFavourite = flag, UpdatedAt = Clock.GetUtcNow() },
            ChatThreadAction.SetPinned => existing with { IsPinned = flag, UpdatedAt = Clock.GetUtcNow() },
            ChatThreadAction.SetFolder => existing with { Folder = string.IsNullOrWhiteSpace(value) ? null : value.Trim(), UpdatedAt = Clock.GetUtcNow() },
            ChatThreadAction.MarkRead => existing with { UnreadCount = 0 },
            ChatThreadAction.Leave => existing with { Archived = true, UpdatedAt = Clock.GetUtcNow() },
            ChatThreadAction.SelectModel => existing with { ModelChoice = string.IsNullOrWhiteSpace(value) ? null : value.Trim(), UpdatedAt = Clock.GetUtcNow() },
            _ => existing,
        };

        var entries = (ThreadEntry[])State.Entries.Clone();
        entries[index] = updated;
        var nextRev = State.Revision + 1;
        var nextActive = parsedAction == ChatThreadAction.Open ? updated.Id : State.ActiveThreadId;
        await Save(State with { Revision = nextRev, ActiveThreadId = nextActive, Entries = entries }, new ChatShelfChanged("thread-managed", updated.Id)).ConfigureAwait(true);
        return new ChatAck(updated.Id, nextRev, 1, ChatWorkspaceDomain.ToSummary(Id.Brain, updated));
    }

    public async Task SetPinnedAsync(string threadId, bool pinned, CancellationToken ct = default)
        => _ = await ManageThreadAsync(threadId, (int)ChatThreadAction.SetPinned, flag: pinned, ct: ct).ConfigureAwait(true);

    public async Task ArchiveAsync(string threadId, CancellationToken ct = default)
        => _ = await ManageThreadAsync(threadId, (int)ChatThreadAction.Archive, ct: ct).ConfigureAwait(true);
}
