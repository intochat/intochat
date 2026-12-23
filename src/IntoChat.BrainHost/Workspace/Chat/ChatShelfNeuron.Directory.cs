using DigitalBrain;
using IntoChat.Chat;
using IntoChat.Neurons;

namespace IntoChat.Modules.Apps;

internal sealed partial class ChatShelfNeuron
{
    [On]
    public async Task On(ListChatDirectory req)
    {
        RequireOwnerBrain();
        ArgumentOutOfRangeException.ThrowIfNegative(req.Skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(req.Take, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(req.Take, Threads.MaxPage);

        var reachable = State.Entries
            .Where(e => e.Archived == req.Archived && (req.Kind is null || e.Kind == req.Kind.Value))
            .OrderByDescending(static e => e.UpdatedAt)
            .ThenBy(static e => e.Id, StringComparer.Ordinal)
            .Take(Threads.MaxListed)
            .ToArray();
        var current = !string.IsNullOrWhiteSpace(State.ActiveThreadId)
            ? State.ActiveThreadId
            : reachable.FirstOrDefault()?.Id;
        await Publish(new ChatDirectoryPage([.. reachable.Skip(req.Skip).Take(req.Take)], reachable.Length, current));
    }

    [On]
    public async Task On(ReadChatDirectoryEntry req)
    {
        RequireOwnerBrain();
        ValidEntryId(req.ThreadId);
        await Publish(new ChatDirectoryEntrySnapshot(FindEntry(req.ThreadId)));
    }

    [On]
    public async Task On(ReadChatLastRevision req)
    {
        RequireOwnerBrain();
        var rev = FindByThreadOrId(req.Thread, Threads.EntryIdFor(Id.Brain, req.Thread))?.LastRevision ?? 0;
        await Publish(new ChatLastRevisionSnapshot(rev));
    }

    [On]
    public async Task On(CreateChatDirectoryThread req)
    {
        RequireOwnerBrain();
        if (req.Posture == ThreadTrustPosture.CrossBrainShared)
        {
            var (sharedEntry, sharedThread) = await CreateSharedEntryCoreAsync(req.Title, req.Kind, string.IsNullOrWhiteSpace(req.Id) ? null : req.Id, req.IncludeIno);
            await Publish(new ChatDirectoryThreadCreated(sharedEntry, sharedThread));
            return;
        }

        ValidEntryId(req.Id);
        var validTitle = Threads.ValidTitle(req.Title);
        if (FindEntry(req.Id) is { } existing)
        {
            await Publish(new ChatDirectoryThreadCreated(existing, existing.Thread ?? ChatDefaults.ThreadId(Id.Brain, req.Id)));
            return;
        }

        var threadId = ChatDefaults.ThreadId(Id.Brain, req.Id);
        var entry = new ThreadEntry(req.Id, validTitle, NextTimestamp(), false, Thread: threadId, TrustPosture: req.Posture, Kind: req.Kind, IsHost: true, IncludeIno: req.IncludeIno);
        await WriteShelfStateAsync([.. State.Entries, entry], State.ActiveThreadId, threadId, "created");
        await Publish(new ChatDirectoryThreadCreated(entry, threadId));
    }

    internal async Task<(ThreadEntry Entry, NeuronId Thread)> CreateSharedEntryCoreAsync(
        string title, ThreadKind kind, string? threadKey, bool? includeIno)
    {
        var cleanTitle = Threads.ValidTitle(title);
        if (kind is not (ThreadKind.DirectPerson or ThreadKind.SharedRoom))
        {
            throw new ArgumentException("Shared threads must use ThreadKind.DirectPerson or ThreadKind.SharedRoom.", nameof(kind));
        }

        var key = string.IsNullOrWhiteSpace(threadKey) ? $"{(kind == ThreadKind.DirectPerson ? "dm" : "room")}-{Guid.NewGuid():N}" : threadKey.Trim();
        var threadId = ChatDefaults.ThreadId(Id.Brain, key);
        var entryId = Threads.EntryIdFor(Id.Brain, threadId);
        var existing = FindByThreadOrId(threadId, entryId);
        if (existing is not null && existing.TrustPosture != ThreadTrustPosture.CrossBrainShared)
        {
            throw new InvalidOperationException($"Thread '{entryId}' already exists with immutable TrustPosture '{existing.TrustPosture}' and cannot be converted to '{ThreadTrustPosture.CrossBrainShared}'.");
        }

        var entry = existing is not null
            ? existing with { Title = cleanTitle, Kind = kind, TrustPosture = ThreadTrustPosture.CrossBrainShared, UpdatedAt = NextTimestamp(), Archived = false, IncludeIno = includeIno ?? existing.IncludeIno }
            : new ThreadEntry(entryId, cleanTitle, NextTimestamp(), false, Thread: threadId, TrustPosture: ThreadTrustPosture.CrossBrainShared, Kind: kind, IsHost: true, IncludeIno: includeIno);
        await WriteShelfStateAsync(State.Entries.Where(e => e.Id != entry.Id).Append(entry).ToArray(), State.ActiveThreadId, threadId, "created");
        return (entry, threadId);
    }

    internal async Task<ThreadEntry> OpenEntryCoreAsync(string id, string? shelfAction = null)
    {
        ValidEntryId(id);
        if (FindEntry(id) is { } existing)
        {
            if (!string.Equals(State.ActiveThreadId, id, StringComparison.Ordinal) || shelfAction is not null)
            {
                await WriteShelfStateAsync(State.Entries, id, shelfAction: shelfAction, shelfThreadId: id);
            }
            return existing;
        }

        var isMain = ChatWorkspaceDomain.IsMain(id);
        var threadId = ChatDefaults.ThreadId(Id.Brain, id);
        var entry = new ThreadEntry(id, isMain ? "Ino" : Threads.NewChat, NextTimestamp(), false, Thread: threadId, IsHost: true, IsPinned: isMain);
        await WriteShelfStateAsync([.. State.Entries, entry], id, shelfAction: shelfAction, shelfThreadId: id);
        return entry;
    }

    internal async Task TouchDirectoryEntryAsync(string id, string? firstMessage, string? latestLine)
    {
        if (!Threads.IsValidId(id)) { return; }
        var line = Threads.PreviewFrom(latestLine);
        var clears = latestLine is { Length: 0 };
        var at = NextTimestamp();
        var entry = FindEntry(id);
        if (entry is null && firstMessage is null) { return; }
        if (entry is null)
        {
            var isMain = ChatWorkspaceDomain.IsMain(id);
            var threadId = ChatDefaults.ThreadId(Id.Brain, id);
            var created = new ThreadEntry(id, isMain ? "Ino" : Threads.TitleFrom(firstMessage), at, false, Thread: threadId, IsHost: true, IsPinned: isMain, Preview: line);
            await WriteShelfStateAsync([.. State.Entries, created], State.ActiveThreadId);
            return;
        }

        var title = entry.Title is Threads.NewChat or Threads.Untitled && firstMessage is not null && Threads.TitleFrom(firstMessage) is var from && from != Threads.NewChat
            ? from
            : entry.Title;
        await WriteShelfStateAsync(ReplaceEntry(entry with { Title = title, UpdatedAt = at, Preview = clears ? null : line ?? entry.Preview }), State.ActiveThreadId);
    }

    internal ThreadEntry[] ReplaceEntry(ThreadEntry next)
        => [.. State.Entries.Select(e => e.Id == next.Id ? next : e)];

    internal static int ComputeUnread(long lastRevision, long lastReadRevision)
        => lastRevision <= lastReadRevision ? 0 : (int)Math.Min(int.MaxValue, lastRevision - lastReadRevision);
}
