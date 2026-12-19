using DigitalBrain;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal static partial class ChatWorkspaceCommandService
{
    public static async Task<ChatThreadSummaryDto> CreateInoSessionAsync(
        ChatWorkspaceCommandHost host, string? title, ModelId? model, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? Threads.NewChat : Threads.ValidTitle(title);
        var dir = host.Threads();
        var entry = await dir.Create("c-" + Guid.NewGuid().ToString("N"), cleanTitle, ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant).ConfigureAwait(true);

        if (model is { Value.Length: > 0 } m) { await dir.SetModel(entry.Id, m.Value).ConfigureAwait(true); entry = entry with { ModelChoice = m.Value }; }
        var conv = host.Conversation(ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, entry.Id, entry));
        await conv.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, cleanTitle, InoAssistantDefinition.DefaultAgentId).ConfigureAwait(true);
        await EnsureAssistantSeatedAsync(host, conv, model, forceReseat: true).ConfigureAwait(true);

        await dir.Open(entry.Id).ConfigureAwait(true);
        await host.SetActiveThreadAsync(entry.Id).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("session-created", entry.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, entry);
    }

    public static async Task<ChatThreadSummaryDto> CreateDmAsync(ChatWorkspaceCommandHost host, AccountId friendAccount, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(friendAccount.Value);
        var friend = (await host.Friends().List().ConfigureAwait(true)).FirstOrDefault(f =>
            string.Equals(f.Account.Value, friendAccount.Value.Trim(), StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Brain.Value, friendAccount.Value.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Friend '{friendAccount.Value}' was not found.");

        var dir = host.Threads();
        var existingPage = await dir.List(archived: false, skip: 0, take: Threads.MaxPage, kind: ThreadKind.DirectPerson).ConfigureAwait(true);
        var existingId = FriendsDomain.ResolveDirectThreadId(host.OwnBrain, friend, existingPage.Entries);
        if (!string.IsNullOrWhiteSpace(existingId) && existingPage.Entries.FirstOrDefault(e => string.Equals(e.Id, existingId, StringComparison.Ordinal)) is { } existingEntry)
        {
            return await AdoptAndOpenExistingDmAsync(host, dir, friend, existingEntry).ConfigureAwait(true);
        }

        var title = string.IsNullOrWhiteSpace(friend.Name) ? friend.Account.Value : friend.Name;
        var roomId = await dir.CreateShared(title, ThreadKind.DirectPerson).ConfigureAwait(true);
        var conv = host.Conversation(roomId);
        await conv.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.DirectPerson, title).ConfigureAwait(true);
        await conv.Invite(friend.Account, friend.Brain).ConfigureAwait(true);
        await host.Friends().LinkDirectThread(friend.Account, ThreadRef.From(roomId).ToWire());

        var opened = await dir.Open(Threads.EntryIdFor(host.OwnBrain, roomId)).ConfigureAwait(true);
        await host.SetActiveThreadAsync(opened.Id).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("dm-created", opened.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, opened);
    }

    public static async Task<ChatThreadSummaryDto> CreateRoomAsync(
        ChatWorkspaceCommandHost host, string title, AccountId[] friendAccounts, bool includeAssistant, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanTitle = Threads.ValidTitle(title);
        var dir = host.Threads();
        var roomId = await dir.CreateShared(cleanTitle, ThreadKind.SharedRoom, includeIno: includeAssistant).ConfigureAwait(true);
        var conv = host.Conversation(roomId);
        await conv.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.SharedRoom, cleanTitle, includeAssistant ? InoAssistantDefinition.DefaultAgentId : null).ConfigureAwait(true);
        await InviteFriendsToRoomAsync(host, conv, friendAccounts).ConfigureAwait(true);

        if (includeAssistant)
        {
            var settings = await ReadSettingsOptionalAsync(host).ConfigureAwait(true);
            await conv.Seat(InoAssistantDefinition.DefaultAgentId, SharedRoomAgentPolicy.Confine(InoAssistantDefinition.For(settings))).ConfigureAwait(true);
        }

        var opened = await dir.Open(Threads.EntryIdFor(host.OwnBrain, roomId)).ConfigureAwait(true);
        await host.SetActiveThreadAsync(opened.Id).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("room-created", opened.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, opened);
    }

    public static async Task<ChatThreadSummaryDto> AddMembersAsync(ChatWorkspaceCommandHost host, string threadId, AccountId[] accounts, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(accounts);
        var entry = await host.Threads().Get(threadId).ConfigureAwait(true) ?? throw new KeyNotFoundException($"No thread '{threadId}' is indexed.");
        if (entry.Kind != ThreadKind.SharedRoom) { throw new InvalidOperationException("Only a room takes more members; a direct message is between two people."); }

        var friends = await host.Friends().List().ConfigureAwait(true);
        var conv = await ResolveConversationAsync(host, threadId).ConfigureAwait(true);
        foreach (var account in accounts.Distinct())
        {
            var friend = friends.FirstOrDefault(f => string.Equals(f.Account.Value, account.Value, StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"Friend '{account.Value}' was not found.");
            await conv.Invite(friend.Account, friend.Brain).ConfigureAwait(true);
        }
        await host.EmitShelfChangedAsync("members-added", entry.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, entry);
    }

    public static async Task<ChatThreadSummaryDto> RemoveMemberAsync(ChatWorkspaceCommandHost host, string threadId, AccountId account, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Value);
        var entry = await host.Threads().Get(threadId).ConfigureAwait(true) ?? throw new KeyNotFoundException($"No thread '{threadId}' is indexed.");
        if (entry.Kind != ThreadKind.SharedRoom) { throw new InvalidOperationException("Only a room removes members; a direct message is ended by either person."); }

        await (await ResolveConversationAsync(host, threadId).ConfigureAwait(true)).RemoveMember(account).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("member-removed", entry.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, entry);
    }

    public static async Task<ChatThreadSummaryDto> OpenThreadAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var entry = await host.Threads().Open(cleanId).ConfigureAwait(true);
        await host.SetActiveThreadAsync(entry.Id).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-opened", entry.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, entry);
    }

    public static async Task RenameThreadAsync(ChatWorkspaceCommandHost host, string threadId, string title, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        var valid = Threads.ValidTitle(title);
        await host.Threads().Rename(cleanId, valid).ConfigureAwait(true);
        try { await (await ResolveConversationAsync(host, cleanId).ConfigureAwait(true)).Rename(valid, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogRenameSyncSkipped(host.Logger, error, cleanId); }
        await host.EmitShelfChangedAsync("thread-renamed", cleanId).ConfigureAwait(true);
    }

    public static async Task ArchiveThreadAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        if (ChatWorkspaceDomain.IsMain(cleanId)) { throw new InvalidOperationException("The pinned 'main' thread cannot be archived."); }
        await host.Threads().Archive(cleanId).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-archived", cleanId).ConfigureAwait(true);
    }

    public static async Task RestoreThreadAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        await host.Threads().Unarchive(cleanId).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-restored", cleanId).ConfigureAwait(true);
    }

    public static async Task<int> ClearTodaySessionsAsync(ChatWorkspaceCommandHost host, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var dir = host.Threads();
        var page = await dir.List(archived: false, skip: 0, take: Threads.MaxPage).ConfigureAwait(true);
        var cleared = 0;
        foreach (var entry in page.Entries.Where(ChatWorkspaceDomain.ShouldClearToday)) { await dir.Archive(entry.Id).ConfigureAwait(true); cleared++; }
        if (cleared > 0)
        {
            await host.SetActiveThreadAsync(ChatWorkspaceDomain.MainThreadId).ConfigureAwait(true);
            await host.EmitShelfChangedAsync("today-cleared", null).ConfigureAwait(true);
        }
        return cleared;
    }

    public static async Task SetFavouriteAsync(ChatWorkspaceCommandHost host, string threadId, bool favourite, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        var dir = host.Threads();
        _ = await dir.Get(cleanId).ConfigureAwait(true) ?? await dir.Open(cleanId).ConfigureAwait(true);
        await dir.SetFavourite(cleanId, favourite).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-favourite", cleanId).ConfigureAwait(true);
    }

    public static async Task SetPinnedAsync(ChatWorkspaceCommandHost host, string threadId, bool pinned, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        var dir = host.Threads();
        _ = await dir.Get(cleanId).ConfigureAwait(true) ?? await dir.Open(cleanId).ConfigureAwait(true);
        await dir.SetPinned(cleanId, pinned).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-pinned", cleanId).ConfigureAwait(true);
    }

    public static async Task SetFolderAsync(ChatWorkspaceCommandHost host, string threadId, string? folder, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        await host.Threads().SetFolder(cleanId, folder).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-folder", cleanId).ConfigureAwait(true);
    }

    private static async Task<ChatThreadSummaryDto> AdoptAndOpenExistingDmAsync(
        ChatWorkspaceCommandHost host, IThreadDirectory dir, Friend friend, ThreadEntry existingEntry)
    {
        var adopted = existingEntry.Thread is { } t ? ThreadRef.From(t) : ThreadRef.Local(host.OwnBrain, existingEntry.Id);
        await host.Friends().LinkDirectThread(friend.Account, adopted.ToWire());
        await dir.Open(existingEntry.Id).ConfigureAwait(true);
        await host.SetActiveThreadAsync(existingEntry.Id).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-opened", existingEntry.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, existingEntry);
    }

    private static async Task InviteFriendsToRoomAsync(ChatWorkspaceCommandHost host, IConversation conv, AccountId[] friendAccounts)
    {
        if (friendAccounts is not { Length: > 0 }) { return; }
        var friends = await host.Friends().List().ConfigureAwait(true);
        foreach (var account in friendAccounts.Distinct())
        {
            var friend = friends.FirstOrDefault(f =>
                string.Equals(f.Account.Value, account.Value, StringComparison.OrdinalIgnoreCase)
                || string.Equals(f.Brain.Value, account.Value, StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"Friend '{account.Value}' was not found.");
            await conv.Invite(friend.Account, friend.Brain).ConfigureAwait(true);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional conversation rename sync skipped for '{ThreadId}'.")]
    private static partial void LogRenameSyncSkipped(ILogger logger, Exception error, string threadId);
}
