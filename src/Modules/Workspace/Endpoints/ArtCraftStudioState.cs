using System.Collections.Concurrent;
using System.Threading.Channels;
using IntoChat.OS.Modules.ArtCraft;

namespace IntoChat.OS.Modules.Apps;

internal sealed record ArtCraftCatalogItemWire(
    string Id,
    string Title,
    string Subtitle,
    string Category,
    string AccentHex,
    string Icon,
    string StaticWebPath,
    string? WebReleaseVersion,
    string? WebReleaseZipUrl,
    int DefaultWebPort,
    int DefaultMcpPort,
    string CliBinary,
    string DefaultDocument,
    string DefaultOutputDocument,
    string DefaultCommandId,
    string DefaultCommandTitle,
    string[] SupportedExtensions,
    string[] DefaultLayersOrTracks);

internal sealed record ArtCraftInstallResultWire(bool Installed, string AppId, string Path);

internal sealed record StudioRecentEntry(string Path, string Name, string Source, DateTimeOffset OpenedAt);

internal sealed record StudioRecordRecentRequest(string? Path, string? Name);

internal sealed record StudioRecentsResponse(
    string Brain,
    string StudioId,
    IReadOnlyList<StudioRecentEntry> Recents,
    IReadOnlyList<StudioRecentEntry> WorkspaceFiles,
    IReadOnlyList<StudioRecentEntry> Items);

internal sealed record StudioRecordRecentResponse(
    bool Ok,
    string Brain,
    string StudioId,
    StudioRecentEntry Entry,
    IReadOnlyList<StudioRecentEntry> Recents);

internal sealed class StudioRecentsStore
{
    private const int MaxEntriesPerStudio = 30;
    private readonly ConcurrentDictionary<string, List<StudioRecentEntry>> _entries = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(string brain, string studioId) => $"{brain.Trim()}:{ArtCraftCatalog.NormalizeAppId(studioId)}";

    public StudioRecentEntry Record(string brain, string studioId, string path, string name, DateTimeOffset openedAt)
    {
        var entry = new StudioRecentEntry(path.Trim(), name.Trim(), "recent", openedAt);
        var list = _entries.GetOrAdd(Key(brain, studioId), static _ => []);
        lock (list)
        {
            list.RemoveAll(e => string.Equals(e.Path, entry.Path, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, entry);
            if (list.Count > MaxEntriesPerStudio) { list.RemoveRange(MaxEntriesPerStudio, list.Count - MaxEntriesPerStudio); }
        }
        return entry;
    }

    public IReadOnlyList<StudioRecentEntry> List(string brain, string studioId)
    {
        if (!_entries.TryGetValue(Key(brain, studioId), out var list)) { return []; }
        lock (list) { return list.ToArray(); }
    }
}

internal sealed class StudioDocumentEventHub
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Channel<string>>> _channels = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(string brain, string studioId) => $"{brain.Trim()}:{ArtCraftCatalog.NormalizeAppId(studioId)}";

    public ChannelReader<string> Subscribe(string brain, string studioId, out Action unsubscribe)
    {
        var key = Key(brain, studioId);
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(32) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false });
        var group = _channels.GetOrAdd(key, static _ => new());
        group[id] = channel;
        unsubscribe = () => { if (_channels.TryGetValue(key, out var g) && g.TryRemove(id, out var removed)) { removed.Writer.TryComplete(); } };
        return channel.Reader;
    }

    public void Publish(string brain, string studioId, string jsonPayload)
    {
        if (!_channels.TryGetValue(Key(brain, studioId), out var group)) { return; }
        foreach (var ch in group.Values) { ch.Writer.TryWrite(jsonPayload); }
    }
}
