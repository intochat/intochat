using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Operations;
using DigitalBrain.State;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Notifications;
using IntoChat.Sdk;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Flutter.Conversations;

[GenerateSerializer, Alias("ui.chat-index-state")]
[ExportableState]
internal sealed partial record ThreadDirectoryState
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public ThreadEntry[] Entries { get; init; } = [];
    [Id(2)] public bool Imported { get; init; }
    [Id(3)] public string? Current { get; init; }
}

[Neuron(Threads.Type)]
internal sealed partial class ThreadDirectoryNeuron(
    ILogger<ThreadDirectoryNeuron> logger,
    IServiceProvider? services = null)
    : UiNeuron<ThreadDirectoryState>, IThreadDirectory
{
    private ThreadDirectoryRelayAuth Auth => new(Id.Brain, IsSameBrainCaller, () => Context.Caller, services, Faulted, logger);

    public Task<ThreadPage> List(bool archived = false, int skip = 0, int take = Threads.MaxPage, ThreadKind? kind = null)
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(take, Threads.MaxPage);

        var reachable = Snapshot.Entries
            .Where(entry => entry.Archived == archived && (kind is null || entry.Kind == kind.Value))
            .OrderByDescending(static entry => entry.UpdatedAt)
            .ThenBy(static entry => entry.Id, StringComparer.Ordinal)
            .Take(Threads.MaxListed).ToArray();
        return Task.FromResult(new ThreadPage([.. reachable.Skip(skip).Take(take)], reachable.Length));
    }

    public Task<ThreadShelf> Shelf()
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        var active = Snapshot.Entries.Where(static entry => !entry.Archived)
            .OrderByDescending(static entry => entry.UpdatedAt).ThenBy(static entry => entry.Id, StringComparer.Ordinal)
            .Take(Threads.MaxListed).ToArray();
        var folders = active.Where(static e => !string.IsNullOrWhiteSpace(e.Folder))
            .Select(static e => e.Folder!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return Task.FromResult(new ThreadShelf(
            [.. active.Where(static e => e.IsFavourite)], [.. active.Where(static e => e.IsPinned)],
            folders, active, active.Sum(static e => e.UnreadCount)));
    }

    public Task<ThreadEntry?> Get(string id) { _ = RequireSameBrain(FriendRelay.Refused); ValidId(id); return Task.FromResult(Find(id)); }

    public async Task<ThreadEntry> Create(
        string id, string title, ThreadTrustPosture posture = ThreadTrustPosture.OwnerTrusted, ThreadKind kind = ThreadKind.DirectAssistant)
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        ValidId(id);
        var validTitle = Threads.ValidTitle(title);
        if (Find(id) is { } existing) { return existing; }

        var threadId = new NeuronId(Id.Brain, IConversation.Type, ThreadRef.Local(Id.Brain, id).Key);
        var entry = new ThreadEntry(id, validTitle, Now(), false, Thread: threadId, TrustPosture: posture, Kind: kind, IsHost: true);
        await Write([.. Snapshot.Entries, entry], Snapshot.Current, threadId, "created");
        return entry;
    }

    public async Task<NeuronId> CreateShared(string title, ThreadKind kind = ThreadKind.SharedRoom, string? threadKey = null, bool? includeIno = null)
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        var cleanTitle = Threads.ValidTitle(title);
        if (kind is not (ThreadKind.DirectPerson or ThreadKind.SharedRoom))
        {
            throw new ArgumentException("Shared threads must use ThreadKind.DirectPerson or ThreadKind.SharedRoom.", nameof(kind));
        }

        var key = string.IsNullOrWhiteSpace(threadKey) ? $"{(kind == ThreadKind.DirectPerson ? "dm" : "room")}-{Guid.NewGuid():N}" : threadKey.Trim();
        var threadId = new NeuronId(Id.Brain, IConversation.Type, ThreadRef.Local(Id.Brain, key).Key);
        var entry = BuildSharedEntry(threadId, Threads.EntryIdFor(Id.Brain, threadId), cleanTitle, kind, includeIno);
        await Write(Snapshot.Entries.Where(e => e.Id != entry.Id).Append(entry).ToArray(), Snapshot.Current, threadId, "created");
        return threadId;
    }

    public async Task<ThreadEntry> Open(string id)
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        ValidId(id);
        if (Find(id) is { } existing)
        {
            if (!string.Equals(Snapshot.Current, id, StringComparison.Ordinal)) { await Write(Snapshot.Entries, id); }
            return existing;
        }

        var isMain = string.Equals(id, "main", StringComparison.OrdinalIgnoreCase);
        var threadId = new NeuronId(Id.Brain, IConversation.Type, ThreadRef.Local(Id.Brain, id).Key);
        var entry = new ThreadEntry(id, isMain ? "Ino" : Threads.NewChat, Now(), false, Thread: threadId, IsHost: true, IsPinned: isMain);
        await Write([.. Snapshot.Entries, entry], id);
        return entry;
    }

    public Task<string?> Current()
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        if (!string.IsNullOrWhiteSpace(Snapshot.Current)) { return Task.FromResult<string?>(Snapshot.Current); }
        var fallback = Snapshot.Entries.Where(static e => !e.Archived && e.TrustPosture == ThreadTrustPosture.OwnerTrusted).OrderByDescending(static e => e.UpdatedAt).FirstOrDefault()?.Id
            ?? Snapshot.Entries.Where(static e => !e.Archived).OrderByDescending(static e => e.UpdatedAt).FirstOrDefault()?.Id
            ?? Snapshot.Entries.OrderByDescending(static e => e.UpdatedAt).FirstOrDefault()?.Id;
        return Task.FromResult(fallback);
    }

    public async Task Rename(string id, string title)
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        var valid = Threads.ValidTitle(title);
        await Update(id, entry => entry.Title == valid ? entry : entry with { Title = valid });
    }

    public async Task Archive(string id) { _ = RequireSameBrain(FriendRelay.Refused); await Update(id, entry => entry.Archived ? entry : entry with { Archived = true }); }
    public async Task Unarchive(string id) { _ = RequireSameBrain(FriendRelay.Refused); await Update(id, entry => entry.Archived ? entry with { Archived = false } : entry); }

    public async Task Touch(string id, string? firstMessage, string? latestLine = null)
    {
        var line = Threads.PreviewFrom(latestLine);
        var clears = latestLine is { Length: 0 };
        _ = RequireSameBrain(FriendRelay.Refused);
        ValidId(id);
        var at = Now();
        var entry = Find(id);
        if (entry is null && firstMessage is null) { return; }
        if (entry is null)
        {
            var threadId = new NeuronId(Id.Brain, IConversation.Type, ThreadRef.Local(Id.Brain, id).Key);
            await Write([.. Snapshot.Entries, new ThreadEntry(id, Threads.TitleFrom(firstMessage), at, false, Thread: threadId, IsHost: true, Preview: line)], Snapshot.Current ?? id);
            return;
        }
        var title = entry.Title is Threads.NewChat or Threads.Untitled && firstMessage is not null && Threads.TitleFrom(firstMessage) is var from && from != Threads.NewChat
            ? from : entry.Title;
        await Write(Replace(entry with { Title = title, UpdatedAt = at, Preview = clears ? null : line ?? entry.Preview }), Snapshot.Current);
    }

    public async Task SetModel(string id, string? modelChoice)
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        if (modelChoice is not null && (string.IsNullOrWhiteSpace(modelChoice) || modelChoice.Length > Threads.ModelChoiceMax || modelChoice.Any(char.IsControl)))
        {
            throw new ArgumentException($"A model choice is null or 1 to {Threads.ModelChoiceMax} characters.", nameof(modelChoice));
        }
        await Update(id, entry => entry.ModelChoice == modelChoice ? entry : entry with { ModelChoice = modelChoice });
    }

    public async Task SetFavourite(string id, bool favourite) { _ = RequireSameBrain(FriendRelay.Refused); await Update(id, e => e.IsFavourite == favourite ? e : e with { IsFavourite = favourite }); }
    public async Task SetPinned(string id, bool pinned) { _ = RequireSameBrain(FriendRelay.Refused); await Update(id, e => e.IsPinned == pinned ? e : e with { IsPinned = pinned }); }
    public async Task SetFolder(string id, string? folder) { _ = RequireSameBrain(FriendRelay.Refused); var v = Threads.ValidFolder(folder); await Update(id, e => e.Folder == v ? e : e with { Folder = v }); }

    public async Task MarkRead(string id, long revision)
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        await Update(id, entry =>
        {
            var nextRead = Math.Max(entry.LastReadRevision, revision);
            var unread = ComputeUnread(entry.LastRevision, nextRead);
            return entry.LastReadRevision == nextRead && entry.UnreadCount == unread ? entry : entry with { LastReadRevision = nextRead, UnreadCount = unread };
        });
    }

    public async Task Leave(NeuronId thread)
    {
        _ = RequireSameBrain(FriendRelay.Refused);
        if (FindByThreadOrId(thread, Threads.EntryIdFor(Id.Brain, thread)) is not { } existing) { return; }
        var next = Snapshot.Entries.Where(e => e.Id != existing.Id).ToArray();
        var nextCurrent = string.Equals(Snapshot.Current, existing.Id, StringComparison.Ordinal) ? null : Snapshot.Current;
        await Write(next, nextCurrent, thread, "left");
    }

    private ThreadEntry BuildSharedEntry(NeuronId threadId, string entryId, string cleanTitle, ThreadKind kind, bool? includeIno)
    {
        var existing = FindByThreadOrId(threadId, entryId);
        if (existing is not null && existing.TrustPosture != ThreadTrustPosture.CrossBrainShared)
        {
            throw new InvalidOperationException($"Thread '{entryId}' already exists with immutable TrustPosture '{existing.TrustPosture}' and cannot be converted to '{ThreadTrustPosture.CrossBrainShared}'.");
        }
        return existing is not null
            ? existing with { Title = cleanTitle, Kind = kind, TrustPosture = ThreadTrustPosture.CrossBrainShared, UpdatedAt = Now(), Archived = false, IncludeIno = includeIno ?? existing.IncludeIno }
            : new ThreadEntry(entryId, cleanTitle, Now(), false, Thread: threadId, TrustPosture: ThreadTrustPosture.CrossBrainShared, Kind: kind, IsHost: true, IncludeIno: includeIno);
    }

    private async Task Update(string id, Func<ThreadEntry, ThreadEntry> change)
    {
        ValidId(id);
        var entry = Find(id) ?? throw new KeyNotFoundException($"No thread '{id}' is indexed.");
        var next = change(entry);
        if (next != entry) { await Write(Replace(next), Snapshot.Current); }
    }

    private Task Write(ThreadEntry[] entries, string? current, NeuronId? thread = null, string? action = null)
    {
        var next = Snapshot with { Revision = Snapshot.Revision + 1, Entries = entries, Imported = true, Current = current };
        return Save(next, new ThreadDirectoryChanged(FullKey, next.Revision, thread, action));
    }

    private ThreadEntry[] Replace(ThreadEntry next) => [.. Snapshot.Entries.Select(entry => entry.Id == next.Id ? next : entry)];
    private ThreadEntry? Find(string id) => Array.Find(Snapshot.Entries, entry => string.Equals(entry.Id, id, StringComparison.Ordinal));
    private ThreadEntry? FindByThreadOrId(NeuronId thread, string entryId)
        => Array.Find(Snapshot.Entries, entry => (entry.Thread is { } t && t == thread) || string.Equals(entry.Id, entryId, StringComparison.Ordinal));

    private DateTimeOffset Now()
    {
        var now = Context.Time.GetUtcNow();
        var latest = Snapshot.Entries.Length == 0 ? DateTimeOffset.MinValue : Snapshot.Entries.Max(static entry => entry.UpdatedAt);
        return now > latest ? now : latest.AddTicks(1);
    }

    private static int ComputeUnread(long lastRevision, long lastReadRevision)
        => lastRevision <= lastReadRevision ? 0 : (int)Math.Min(int.MaxValue, lastRevision - lastReadRevision);

    private static string ValidId(string id)
        => Threads.IsValidId(id) ? id : throw new ArgumentException("Thread id must be 1 to 256 non-control characters.", nameof(id));

    private async Task Faulted(string operation, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try { await Publish(new OperationFaulted(operation, "threads.read", Retryable: true, detail)).ConfigureAwait(true); }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            WarnPublishingFault(logger, publishError, operation);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {Operation} fault")]
    private static partial void WarnPublishingFault(ILogger logger, Exception exception, string operation);
}
