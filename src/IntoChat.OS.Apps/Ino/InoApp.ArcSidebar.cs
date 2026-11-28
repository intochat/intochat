using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Flutter.Conversations;

namespace IntoChat.OS.Apps.Ino;

public sealed partial class InoApp
{
    private async Task ActivateArcSidebarAsync()
    {
        await TryOptionalAsync("thread-directory-follow", async () =>
        {
            await Follow<IThreadDirectory, ThreadDirectoryChanged>(IThreadDirectory.DefaultKey);
            await Follow<IThreadDirectory, ThreadRevisionChanged>(IThreadDirectory.DefaultKey);
        });
        await RefreshShelfAsync(commit: false);
    }

    private async Task RefreshShelfAsync(bool commit = true)
    {
        var shelf = await Messenger.ReadShelfAsync();
        var archived = State.HistoryOpen ? await Messenger.ReadArchivedSessionsAsync() : State.ArchivedSessions?.ToThreadPage();
        var changed = shelf is not null && ShelfChanged(State.Shelf?.ToThreadShelf(), shelf);
        var nextArchived = archived is not null ? InoThreadPageSnapshot.From(archived) : State.ArchivedSessions;
        if (State.HistoryOpen && !Equals(nextArchived, State.ArchivedSessions))
        {
            changed = true;
        }

        if (shelf is null && !State.HistoryOpen)
        {
            return;
        }

        var next = State with
        {
            Shelf = shelf is not null ? InoThreadShelfSnapshot.From(shelf) : State.Shelf,
            ArchivedSessions = nextArchived,
        };

        if (!commit)
        {
            if (changed || (State.Shelf is null && shelf is not null))
            {
                await Show(next with { Messages = null });
            }
            return;
        }

        if (changed)
        {
            await Commit(next);
        }
    }

    private static bool ShelfChanged(ThreadShelf? previous, ThreadShelf next)
        => previous is null
            || previous.TotalUnread != next.TotalUnread
            || !previous.Folders.SequenceEqual(next.Folders, StringComparer.Ordinal)
            || !EntriesVisiblyEqual(previous.Favourites, next.Favourites)
            || !EntriesVisiblyEqual(previous.Pinned, next.Pinned)
            || !EntriesVisiblyEqual(previous.Entries, next.Entries);

    private static bool EntriesVisiblyEqual(ThreadEntry[] left, ThreadEntry[] right)
    {
        if (left.Length != right.Length) { return false; }
        for (var i = 0; i < left.Length; i++)
        {
            var a = left[i];
            var b = right[i];
            if (!string.Equals(a.Id, b.Id, StringComparison.Ordinal)
                || !string.Equals(a.Title, b.Title, StringComparison.Ordinal)
                || !string.Equals(a.Folder, b.Folder, StringComparison.Ordinal)
                || a.IsFavourite != b.IsFavourite
                || a.IsPinned != b.IsPinned
                || a.Archived != b.Archived
                || a.UnreadCount != b.UnreadCount
                || a.Kind != b.Kind
                || a.TrustPosture != b.TrustPosture
                || a.Thread != b.Thread)
            {
                return false;
            }
        }
        return true;
    }

    [On]
    public Task OnThreadDirectoryChanged(ThreadDirectoryChanged? changed)
        => changed is not null ? RefreshShelfAsync(commit: true) : Task.CompletedTask;

    [On]
    public Task OnThreadRevisionChanged(ThreadRevisionChanged? changed)
        => changed is not null ? RefreshShelfAsync(commit: true) : Task.CompletedTask;

    [On]
    public Task ToggleSidebar(InoToggleSidebar request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Commit(State with { SidebarCollapsed = !State.SidebarCollapsed, NewMenuOpen = false });
    }

    [On]
    public Task ToggleNewMenu(InoToggleNewMenu request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Commit(State with { NewMenuOpen = !State.NewMenuOpen });
    }

    [On]
    public async Task ToggleHistory(InoToggleHistory request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var nextOpen = !State.HistoryOpen;
        var archived = nextOpen
            ? InoThreadPageSnapshot.From(await Messenger.ReadArchivedSessionsAsync() ?? new ThreadPage([], 0))
            : State.ArchivedSessions;
        await Commit(State with { HistoryOpen = nextOpen, ArchivedSessions = archived });
    }

    [On]
    public async Task ToggleFavourite(InoToggleFavourite request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = string.IsNullOrWhiteSpace(request.ConversationId) ? State.ConversationId : request.ConversationId.Trim();
        await Messenger.SetFavouriteAsync(targetId, request.Favourite);
        await RefreshShelfAsync(commit: true);
    }

    [On]
    public async Task TogglePin(InoTogglePin request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = string.IsNullOrWhiteSpace(request.ConversationId) ? State.ConversationId : request.ConversationId.Trim();
        await Messenger.SetPinnedAsync(targetId, request.Pinned);
        await RefreshShelfAsync(commit: true);
    }

    [On]
    public async Task SetFolder(InoSetFolder request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = string.IsNullOrWhiteSpace(request.ConversationId) ? State.ConversationId : request.ConversationId.Trim();
        await Messenger.SetFolderAsync(targetId, request.Folder);
        await RefreshShelfAsync(commit: true);
    }

    [On]
    public async Task ArchiveThread(InoArchiveThread request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetId = string.IsNullOrWhiteSpace(request.ConversationId) ? State.ConversationId : request.ConversationId.Trim();
        await Messenger.ArchiveAsync(targetId);
        await RefreshShelfAsync(commit: true);
    }

    [On]
    public async Task RestoreThread(InoRestoreThread request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ConversationId)) { return; }
        await Messenger.UnarchiveAsync(request.ConversationId.Trim());
        var archived = InoThreadPageSnapshot.From(await Messenger.ReadArchivedSessionsAsync() ?? new ThreadPage([], 0));
        await Commit(State with { ArchivedSessions = archived });
        await RefreshShelfAsync(commit: true);
    }

    [On]
    public async Task ClearToday(InoClearToday request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await Messenger.ClearTodayAsync();
        await RefreshShelfAsync(commit: true);
    }

    [On]
    public async Task CreateRoom(InoCreateRoom request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var title = string.IsNullOrWhiteSpace(request.Title) ? "Shared Room" : request.Title.Trim();
        var kind = string.Equals(request.Kind, "DirectPerson", StringComparison.OrdinalIgnoreCase)
            ? ThreadKind.DirectPerson
            : ThreadKind.SharedRoom;
        var roomId = await Messenger.CreateSharedRoomAsync(title, kind);
        if (roomId is null)
        {
            await Commit(State with { NewMenuOpen = false });
            return;
        }
        await Messenger.ConfigureSharedRoomAsync(roomId.Value.Key, ThreadTrustPosture.CrossBrainShared, kind, title);
        await RefreshShelfAsync(commit: false);
        var entryId = Threads.EntryIdFor(CurrentBrain, roomId.Value);
        await Commit(State with { NewMenuOpen = false });
        await SwitchConversationAsync(entryId, allowSameThreadRefresh: true);
    }

    [On]
    public Task OpenPinnedApps(InoOpenPinnedApps request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var artifact = State.ActiveArtifact is { Kind: not InoDrawerArtifact.EngineerPrKind } existing
            ? existing
            : new InoDrawerArtifact(
                Id: $"pinned-apps:{State.ConversationId}",
                Title: string.IsNullOrWhiteSpace(State.Title) ? "Pinned Apps" : $"{State.Title} · Pinned Apps",
                Kind: "pinned-apps",
                Status: "done");
        return Commit(State with
        {
            DrawerOpen = true,
            DrawerTab = InoArcSidebar.DrawerTabPinnedApps,
            ActiveArtifact = artifact,
        });
    }
}
