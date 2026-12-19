using DigitalBrain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Notifications;
using IntoChat.Sdk;

namespace IntoChat.OS.Modules.Flutter.Conversations;

internal sealed partial class ThreadDirectoryNeuron
{
    public async Task Invited(NeuronId thread, string? title = null, ThreadKind? kind = null)
    {
        await Auth.RequireNoticeOf(thread);
        var entryId = Threads.EntryIdFor(Id.Brain, thread);
        var existing = FindByThreadOrId(thread, entryId);
        var resolvedKind = kind ?? existing?.Kind ?? ThreadKind.SharedRoom;
        var cleanTitle = !string.IsNullOrWhiteSpace(title) ? title.Trim() : existing?.Title ?? entryId;
        var entry = BuildInvitedEntry(thread, entryId, existing, resolvedKind, cleanTitle);

        using (Auth.OwnModuleIfForeign()) { await Write(Snapshot.Entries.Where(e => e.Id != entry.Id).Append(entry).ToArray(), Snapshot.Current, thread, "invited"); }
        await SendSafeAsync(() => ThreadDirectoryNotifications.NotifyInviteAsync(SendNotificationAsync, entry.Id, cleanTitle, resolvedKind));
    }

    public async Task Changed(NeuronId thread, long revision, string? preview = null)
    {
        await Auth.RequireNoticeOf(thread);
        var entryId = Threads.EntryIdFor(Id.Brain, thread);
        var existing = FindByThreadOrId(thread, entryId);
        var previousUnread = existing?.UnreadCount ?? 0;
        var nextRevision = Math.Max(existing?.LastRevision ?? 0, revision);
        var unread = ComputeUnread(nextRevision, existing?.LastReadRevision ?? 0);
        var entry = BuildChangedEntry(thread, entryId, existing, nextRevision, unread, preview);

        var nextState = Snapshot with { Revision = Snapshot.Revision + 1, Entries = Snapshot.Entries.Where(e => e.Id != entry.Id).Append(entry).ToArray() };
        using (Auth.OwnModuleIfForeign()) { await Save(nextState, new ThreadRevisionChanged(thread, nextRevision)); }
        if (unread > previousUnread && !string.Equals(Snapshot.Current, entry.Id, StringComparison.Ordinal))
        {
            await SendSafeAsync(() => ThreadDirectoryNotifications.NotifyActivityAsync(SendNotificationAsync, entry, nextRevision, unread));
        }
    }

    public async Task CallActivity(NeuronId thread, string roomId, bool active, bool videoEnabled = false, string? hostBrain = null, string? callerName = null)
    {
        await Auth.RequireNoticeOf(thread);
        var entryId = Threads.EntryIdFor(Id.Brain, thread);
        var existing = FindByThreadOrId(thread, entryId);
        var label = !string.IsNullOrWhiteSpace(callerName) ? callerName.Trim() : (!string.IsNullOrWhiteSpace(existing?.Title) ? existing.Title : entryId);

        using (Auth.OwnModuleIfForeign())
        {
            await PersistCallActivityAsync(thread, existing, roomId, active, videoEnabled, hostBrain);
        }
        if (active)
        {
            await SendSafeAsync(() => ThreadDirectoryNotifications.NotifyCallAsync(
                SendNotificationAsync, existing?.Id ?? entryId, label, existing?.Title, roomId, videoEnabled, hostBrain, Context.Time.GetUtcNow()));
        }
    }

    public Task<long> LastRevision(NeuronId thread)
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        return Task.FromResult(FindByThreadOrId(thread, Threads.EntryIdFor(Id.Brain, thread))?.LastRevision ?? 0);
    }

    public async Task InvitedToConversation(ConversationInvite invite)
    {
        ArgumentNullException.ThrowIfNull(invite);
        await Auth.RequireInvitationTo(invite);
        var thread = new NeuronId(invite.Brain, IConversation.Type, IConversation.KeyOf(invite.Conversation));
        var entryId = Threads.EntryIdFor(Id.Brain, thread);
        var entry = BuildInvitedEntry(thread, entryId, FindByThreadOrId(thread, entryId), ThreadKind.SharedRoom, invite.Title, forceUnread: false);
        var nextState = Snapshot with { Revision = Snapshot.Revision + 1, Entries = Snapshot.Entries.Where(e => e.Id != entry.Id).Append(entry).ToArray() };
        using (Auth.OwnModuleIfForeign()) { await Save(nextState, new ThreadDirectoryChanged(FullKey, nextState.Revision, thread, "invited")); }
    }

    public async Task Removed(NeuronId thread)
    {
        await Auth.RequireNoticeOf(thread);
        var entryId = Threads.EntryIdFor(Id.Brain, thread);
        if (FindByThreadOrId(thread, entryId) is null) { return; }
        using (Auth.OwnModuleIfForeign())
        {
            await Write([.. Snapshot.Entries.Where(entry => entry.Thread != thread && !string.Equals(entry.Id, entryId, StringComparison.Ordinal))], Snapshot.Current, thread, "removed");
        }
    }

    internal static string OpenThreadActionUrl(string entryId, string? roomId = null, bool videoEnabled = false, string? hostBrain = null)
        => ThreadDirectoryNotifications.OpenThreadActionUrl(entryId, roomId, videoEnabled, hostBrain);

    private ThreadEntry BuildInvitedEntry(NeuronId thread, string entryId, ThreadEntry? existing, ThreadKind kind, string title, bool forceUnread = true)
    {
        var unread = forceUnread ? Math.Max(existing?.UnreadCount ?? 0, 1) : (existing?.UnreadCount ?? 0);
        return existing is not null
            ? existing with { Title = title, Kind = kind, TrustPosture = ThreadTrustPosture.CrossBrainShared, Thread = thread, UpdatedAt = Now(), Archived = false, UnreadCount = unread, IsHost = thread.Brain == Id.Brain }
            : new ThreadEntry(entryId, title, Now(), false, Thread: thread, TrustPosture: ThreadTrustPosture.CrossBrainShared, Kind: kind, UnreadCount: unread, IsHost: thread.Brain == Id.Brain);
    }

    private ThreadEntry BuildChangedEntry(NeuronId thread, string entryId, ThreadEntry? existing, long nextRevision, int unread, string? preview)
    {
        var line = Threads.PreviewFrom(preview);
        var clears = preview is { Length: 0 };
        return existing is not null
            ? existing with { Thread = thread, LastRevision = nextRevision, UnreadCount = unread, UpdatedAt = Now(), Preview = clears ? null : line ?? existing.Preview }
            : new ThreadEntry(entryId, entryId, Now(), false, Thread: thread, TrustPosture: ThreadTrustPosture.CrossBrainShared,
                Kind: ThreadKind.SharedRoom, LastRevision: nextRevision, LastReadRevision: 0, UnreadCount: unread, Preview: line, IsHost: thread.Brain == Id.Brain);
    }

    private async Task PersistCallActivityAsync(NeuronId thread, ThreadEntry? existing, string roomId, bool active, bool videoEnabled, string? hostBrain)
    {
        if (existing is { } found)
        {
            var next = found with
            {
                ActiveCallRoomId = active ? roomId.Trim() : null,
                ActiveCallHostBrainId = active && !string.IsNullOrWhiteSpace(hostBrain) ? hostBrain.Trim() : null,
                ActiveCallVideo = active && videoEnabled,
            };
            if (next != found) { await Write(Replace(next), Snapshot.Current, thread, active ? "call-started" : "call-ended"); }
            return;
        }
        await Publish(new ThreadDirectoryChanged(FullKey, Snapshot.Revision + 1, thread, active ? "call-started" : "call-ended"));
    }

    private Task SendNotificationAsync(NotificationRequest request)
        => Context.Get<INotificationsInbox>(INotificationsInbox.Key(Id.Brain.Value)).SendAsync(request);

    private async Task SendSafeAsync(Func<Task> send)
    {
        try { await send(); }
        catch (Exception error) when (error is not OperationCanceledException) { await Faulted("threads.notify", error).ConfigureAwait(true); }
    }
}
