using DigitalBrain;
using IntoChat.Chat;
using IntoChat.Modules.Notifications;
using IntoChat.Neurons;
using IntoChat.Sdk;

namespace IntoChat.Modules.Apps;

internal sealed partial class ChatShelfNeuron
{
    [On]
    public async Task On(RelayChatInvite req)
    {
        await RelayAuth.RequireNoticeOf(req.Thread);
        var entryId = Threads.EntryIdFor(Id.Brain, req.Thread);
        var existing = FindByThreadOrId(req.Thread, entryId);
        var resolvedKind = req.Kind ?? existing?.Kind ?? ThreadKind.SharedRoom;
        var cleanTitle = !string.IsNullOrWhiteSpace(req.Title) ? req.Title.Trim() : existing?.Title ?? entryId;
        var entry = BuildInvitedEntry(req.Thread, entryId, existing, resolvedKind, cleanTitle, forceUnread: true);

        using (RelayAuth.OwnModuleIfForeign())
        {
            await WriteShelfStateAsync(State.Entries.Where(e => e.Id != entry.Id).Append(entry).ToArray(), State.ActiveThreadId, req.Thread, "invited", "invited", entry.Id);
        }
        await SendSafeNotificationAsync(() => ThreadDirectoryNotifications.NotifyInviteAsync(SendNotificationAsync, entry.Id, cleanTitle, resolvedKind));
    }

    [On]
    public async Task On(RelayChatConversationInvite req)
    {
        ArgumentNullException.ThrowIfNull(req.Invite);
        await RelayAuth.RequireInvitationTo(req.Invite);
        var thread = ChatDefaults.ThreadId(req.Invite.Brain, req.Invite.Conversation);
        var entryId = Threads.EntryIdFor(Id.Brain, thread);
        var entry = BuildInvitedEntry(thread, entryId, FindByThreadOrId(thread, entryId), ThreadKind.SharedRoom, req.Invite.Title, forceUnread: false);
        using (RelayAuth.OwnModuleIfForeign())
        {
            await WriteShelfStateAsync(State.Entries.Where(e => e.Id != entry.Id).Append(entry).ToArray(), State.ActiveThreadId, thread, "invited", "invited", entry.Id);
        }
    }

    [On]
    public async Task On(RelayChatRevisionChanged req)
    {
        await RelayAuth.RequireNoticeOf(req.Thread);
        var entryId = Threads.EntryIdFor(Id.Brain, req.Thread);
        var existing = FindByThreadOrId(req.Thread, entryId);
        var previousUnread = existing?.UnreadCount ?? 0;
        var nextRevision = Math.Max(existing?.LastRevision ?? 0, req.Revision);
        var unread = ComputeUnread(nextRevision, existing?.LastReadRevision ?? 0);
        var entry = BuildChangedEntry(req.Thread, entryId, existing, nextRevision, unread, req.Preview);
        var nextState = State with { Revision = State.Revision + 1, Entries = State.Entries.Where(e => e.Id != entry.Id).Append(entry).ToArray() };
        using (RelayAuth.OwnModuleIfForeign())
        {
            await Save(nextState, [new ThreadRevisionChanged(req.Thread, nextRevision), new ChatShelfChanged("thread-revision-changed", entry.Id)]);
        }

        if (unread > previousUnread && !string.Equals(State.ActiveThreadId, entry.Id, StringComparison.Ordinal))
        {
            await SendSafeNotificationAsync(() => ThreadDirectoryNotifications.NotifyActivityAsync(SendNotificationAsync, entry, nextRevision, unread));
        }
    }

    [On]
    public async Task On(RelayChatRemoved req)
    {
        await RelayAuth.RequireNoticeOf(req.Thread);
        var entryId = Threads.EntryIdFor(Id.Brain, req.Thread);
        if (FindByThreadOrId(req.Thread, entryId) is null) { return; }
        using (RelayAuth.OwnModuleIfForeign())
        {
            var remaining = State.Entries.Where(e => e.Thread != req.Thread && !string.Equals(e.Id, entryId, StringComparison.Ordinal)).ToArray();
            await WriteShelfStateAsync(remaining, State.ActiveThreadId, req.Thread, "removed", "removed", entryId);
        }
    }

    [On]
    public async Task On(RelayChatCallActivity req)
    {
        await RelayAuth.RequireNoticeOf(req.Thread);
        var entryId = Threads.EntryIdFor(Id.Brain, req.Thread);
        var existing = FindByThreadOrId(req.Thread, entryId);
        var label = !string.IsNullOrWhiteSpace(req.CallerName) ? req.CallerName.Trim() : (!string.IsNullOrWhiteSpace(existing?.Title) ? existing.Title : entryId);
        var action = req.Active ? "call-started" : "call-ended";
        using (RelayAuth.OwnModuleIfForeign())
        {
            if (existing is { } found)
            {
                var next = found with
                {
                    ActiveCallRoomId = req.Active ? req.RoomId.Trim() : null,
                    ActiveCallHostBrainId = req.Active && !string.IsNullOrWhiteSpace(req.HostBrain) ? req.HostBrain.Trim() : null,
                    ActiveCallVideo = req.Active && req.VideoEnabled,
                };
                if (next != found) { await WriteShelfStateAsync(ReplaceEntry(next), State.ActiveThreadId, req.Thread, action, action, next.Id); }
            }
            else
            {
                await Publish(new ThreadDirectoryChanged(Id.FullKey(), State.Revision + 1, req.Thread, action));
                await Publish(new ChatShelfChanged(action, entryId));
            }
        }

        if (req.Active)
        {
            await SendSafeNotificationAsync(() => ThreadDirectoryNotifications.NotifyCallAsync(
                SendNotificationAsync, existing?.Id ?? entryId, label, existing?.Title, req.RoomId, req.VideoEnabled, req.HostBrain, Context.Time.GetUtcNow()));
        }
    }

    private ThreadEntry BuildInvitedEntry(NeuronId thread, string entryId, ThreadEntry? existing, ThreadKind kind, string title, bool forceUnread)
    {
        var unread = forceUnread ? Math.Max(existing?.UnreadCount ?? 0, 1) : (existing?.UnreadCount ?? 0);
        return existing is not null
            ? existing with { Title = title, Kind = kind, TrustPosture = ThreadTrustPosture.CrossBrainShared, Thread = thread, UpdatedAt = NextTimestamp(), Archived = false, UnreadCount = unread, IsHost = thread.Brain == Id.Brain }
            : new ThreadEntry(entryId, title, NextTimestamp(), false, Thread: thread, TrustPosture: ThreadTrustPosture.CrossBrainShared, Kind: kind, UnreadCount: unread, IsHost: thread.Brain == Id.Brain);
    }

    private ThreadEntry BuildChangedEntry(NeuronId thread, string entryId, ThreadEntry? existing, long nextRevision, int unread, string? preview)
    {
        var line = Threads.PreviewFrom(preview);
        var clears = preview is { Length: 0 };
        return existing is not null
            ? existing with { Thread = thread, LastRevision = nextRevision, UnreadCount = unread, UpdatedAt = NextTimestamp(), Preview = clears ? null : line ?? existing.Preview }
            : new ThreadEntry(entryId, entryId, NextTimestamp(), false, Thread: thread, TrustPosture: ThreadTrustPosture.CrossBrainShared,
                Kind: ThreadKind.SharedRoom, LastRevision: nextRevision, LastReadRevision: 0, UnreadCount: unread, Preview: line, IsHost: thread.Brain == Id.Brain);
    }

    private Task SendNotificationAsync(NotificationRequest request)
        => Context.Get<INotificationsInbox>(INotificationsInbox.Key(Id.Brain.Value)).SendAsync(request);

    private async Task SendSafeNotificationAsync(Func<Task> send)
    {
        try { await send(); }
        catch (Exception error) when (error is not OperationCanceledException) { _ = error; }
    }
}
