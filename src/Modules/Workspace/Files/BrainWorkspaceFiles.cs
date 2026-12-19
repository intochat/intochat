using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Apps;

internal sealed class BrainWorkspaceFiles(ICapabilityBroker broker, BrainId brain)
{
    public const long MaxReadBytes = 16 * 1024 * 1024;
    public const string WorkMount = "work";
    public const string LocalMount = "local";
    public const string DriveMount = "drive";
    private const string WorkspaceNeuronType = "local-cloud";
    private const string LocalDiskNeuronType = "local-disk";
    private const string WindowsNeuronType = "windows";
    private const string DriveNeuronType = "google-drive";

    public static string ConnectionKey(BrainId brain) => ConnectionKey(brain, WorkMount);

    public static string ConnectionKey(BrainId brain, string mount) => mount switch
    {
        LocalMount => new NeuronId(brain, LocalDiskNeuronType, "main").ToString(),
        DriveMount => new NeuronId(brain, DriveNeuronType, "main").ToString(),
        _ => new NeuronId(brain, WorkspaceNeuronType, "main").ToString(),
    };

    public static string MountForConnection(string? connectionKey)
        => BrainWorkspacePathOps.MountForConnection(connectionKey);

    public static string DisplayPathOf(string connectionKey, Item item, IReadOnlyList<Item>? ancestors = null)
        => BrainWorkspacePathOps.DisplayPathOf(connectionKey, item, ancestors);

    public static (string Mount, string Relative) ParsePath(string? path)
        => BrainWorkspacePathOps.ParsePath(path);

    public static string Normalize(string? path)
        => BrainWorkspacePathOps.Normalize(path);

    public static string Stored(string path)
        => BrainWorkspacePathOps.Stored(path);

    public static string Stored(string mount, string relative)
        => BrainWorkspacePathOps.Stored(mount, relative);

    public async Task<string?> Located(string? path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path)) { return null; }
        (string Mount, string Relative) parsed;
        try { parsed = ParsePath(path); }
        catch (ArgumentException) { return null; }
        var (_, storage) = await ResolveConnection(parsed.Mount, ct).ConfigureAwait(true);
        return await Walk(storage, parsed.Mount, parsed.Relative, ct).ConfigureAwait(true) is { Kind: ItemKind.File }
            ? Stored(parsed.Mount, parsed.Relative)
            : null;
    }

    public async Task<IStorage> Storage(CancellationToken ct = default)
        => (await ResolveConnection(WorkMount, ct).ConfigureAwait(true)).Storage;

    public async Task<(string ConnectionKey, IStorage Storage)> ResolveConnection(string mount, CancellationToken ct = default)
    {
        var preferredKey = ConnectionKey(brain, mount);
        var connections = await broker.ResolveAll<IStorage>(brain, ct).ConfigureAwait(true);
        var exact = connections.FirstOrDefault(connection => string.Equals(connection.ConnectionKey, preferredKey, StringComparison.Ordinal));
        if (exact is not null) { return (exact.ConnectionKey, exact.Capability); }

        var neuronType = mount switch { LocalMount => LocalDiskNeuronType, DriveMount => DriveNeuronType, _ => WorkspaceNeuronType };
        var byType = connections.FirstOrDefault(c => c.ConnectionKey.StartsWith(brain.Value + "/" + neuronType + "/", StringComparison.Ordinal));
        if (byType is not null) { return (byType.ConnectionKey, byType.Capability); }

        if (mount == LocalMount)
        {
            var win = connections.FirstOrDefault(c => c.ConnectionKey.StartsWith(brain.Value + "/" + WindowsNeuronType + "/", StringComparison.Ordinal));
            if (win is not null) { return (win.ConnectionKey, win.Capability); }
        }

        throw new InvalidOperationException($"This brain's {mount} storage is not available.");
    }

    public async Task<Item?> Find(string path, CancellationToken ct = default)
    {
        var (mount, relative) = ParsePath(path);
        var (_, storage) = await ResolveConnection(mount, ct).ConfigureAwait(true);
        return await Walk(storage, mount, relative, ct).ConfigureAwait(true);
    }

    public async Task<IReadOnlyList<Item>> List(string folder, CancellationToken ct = default)
    {
        var (mount, relative) = ParsePath(folder);
        var (_, storage) = await ResolveConnection(mount, ct).ConfigureAwait(true);
        return await Walk(storage, mount, relative, ct).ConfigureAwait(true) is { Kind: ItemKind.Folder } item
            ? await BrainWorkspacePathOps.All(storage, item.Id, ct).ConfigureAwait(true)
            : [];
    }

    public async Task<IReadOnlyList<(string Path, Item Item)>> Search(string? text, CancellationToken ct = default)
    {
        var storage = await Storage(ct).ConfigureAwait(true);
        var found = new List<(string, Item)>();
        string? cursor = null;
        do
        {
            var page = await storage.Search(new SearchQuery(text?.Trim() ?? "", Cursor: cursor), ct).ConfigureAwait(true);
            foreach (var item in page.Items.Where(item => item.Kind == ItemKind.File))
            {
                var above = await storage.Ancestors(item.Id, ct).ConfigureAwait(true);
                found.Add((string.Join('/', above.Skip(1).Select(folder => folder.Name).Append(item.Name)), item));
            }
            cursor = page.NextCursor;
        }
        while (cursor is not null && found.Count < 500);
        return found;
    }

    public async Task<byte[]?> Read(string path, long maxBytes = MaxReadBytes, CancellationToken ct = default)
    {
        var (mount, relative) = ParsePath(path);
        var (_, storage) = await ResolveConnection(mount, ct).ConfigureAwait(true);
        if (await Walk(storage, mount, relative, ct).ConfigureAwait(true) is not { Kind: ItemKind.File } item) { return null; }
        return (await storage.Read(item.Id, new ByteRange(0, maxBytes), ct).ConfigureAwait(true)).Bytes.ToArray();
    }

    public async Task<Item> Write(string path, ReadOnlyMemory<byte> content, ConflictPolicy conflict = ConflictPolicy.Overwrite, CancellationToken ct = default)
    {
        var (mount, relative) = ParsePath(path);
        if (relative.Length == 0) { throw new ArgumentException("The path names no file.", nameof(path)); }
        var slash = relative.LastIndexOf('/');
        var (folderPath, name) = slash < 0 ? ("", relative) : (relative[..slash], relative[(slash + 1)..]);
        var (_, storage) = await ResolveConnection(mount, ct).ConfigureAwait(true);
        var folder = await BrainWorkspacePathOps.EnsureFolder(storage, mount, folderPath, ct).ConfigureAwait(true);
        if (await Child(storage, folder.Id, name, ct).ConfigureAwait(true) is { Kind: ItemKind.Folder })
        {
            throw new ArgumentException("That path is a folder.", nameof(path));
        }

        var plan = WritePlan.WriteFile(folder.Id, name, ReadOnlyMemory<byte>.Empty, conflict) with { Inline = null };
        await using var writer = await storage.OpenWrite(plan, ct).ConfigureAwait(true);
        await writer.Content.WriteAsync(content, ct).ConfigureAwait(true);
        var id = await writer.Commit(ct).ConfigureAwait(true);
        return await storage.Stat(id, ct).ConfigureAwait(true);
    }

    internal static Task<Item?> Walk(IStorage storage, string mount, string relative, CancellationToken ct)
        => BrainWorkspacePathOps.Walk(storage, mount, relative, ct);

    internal static Task<Item?> Child(IStorage storage, ItemId folder, string name, CancellationToken ct)
        => BrainWorkspacePathOps.Child(storage, folder, name, ct);
}
