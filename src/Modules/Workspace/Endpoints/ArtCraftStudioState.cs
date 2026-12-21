using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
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

internal sealed record StudioBridgeReadyRequest(string? WindowId = null, string? DocumentPath = null);

internal sealed record StudioBridgeReadyResponse(
    bool Ready,
    string Brain,
    string StudioId,
    string? WindowId,
    string? DocumentPath,
    DateTimeOffset? ReadyAt);

internal sealed class StudioMountHandshake
{
    private readonly ConcurrentDictionary<string, StudioBridgeReadyResponse> _ready = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, TaskCompletionSource<bool>>> _waiters = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(string brain, string studioId) => $"{brain.Trim()}:{ArtCraftCatalog.NormalizeAppId(studioId)}";

    public StudioBridgeReadyResponse MarkBridgeReady(string brain, string studioId, string? windowId, string? documentPath, DateTimeOffset now)
    {
        var normStudio = ArtCraftCatalog.NormalizeAppId(studioId);
        var status = new StudioBridgeReadyResponse(true, brain.Trim(), normStudio, windowId?.Trim(), documentPath?.Trim(), now);
        var key = Key(brain, normStudio);
        _ready[key] = status;
        if (_waiters.TryGetValue(key, out var group))
        {
            foreach (var entry in group)
            {
                if (group.TryRemove(entry.Key, out var tcs)) { tcs.TrySetResult(true); }
            }
        }
        return status;
    }

    public StudioBridgeReadyResponse? TryGetStatus(string brain, string studioId)
        => string.IsNullOrWhiteSpace(brain) || string.IsNullOrWhiteSpace(studioId)
            ? null
            : _ready.GetValueOrDefault(Key(brain, studioId));

    public async Task<bool> WaitForBridgeReadyAsync(
        string brain, string studioId, TimeSpan timeout, TimeProvider timeProvider, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brain) || string.IsNullOrWhiteSpace(studioId)) { return false; }
        var key = Key(brain, studioId);
        if (_ready.ContainsKey(key)) { return true; }
        if (timeout <= TimeSpan.Zero) { return false; }

        var id = Guid.NewGuid();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var group = _waiters.GetOrAdd(key, static _ => new());
        group[id] = tcs;
        if (_ready.ContainsKey(key)) { group.TryRemove(id, out _); return true; }

        using var timeoutCts = new CancellationTokenSource(timeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        using var reg = linked.Token.Register(static state => ((TaskCompletionSource<bool>)state!).TrySetResult(false), tcs);
        try { return await tcs.Task.ConfigureAwait(false); }
        finally { group.TryRemove(id, out _); }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(StudioBridgeReadyRequest))]
[JsonSerializable(typeof(StudioBridgeReadyResponse))]
internal sealed partial class StudioBridgeJsonContext : JsonSerializerContext;
