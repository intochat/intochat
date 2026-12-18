using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Modules.Apps;

// The brain's VFS addressed by canonical mount path: "/work/reports/q4.csv" (local-cloud/main),
// "/local/Documents/notes.md" (local-disk/main), or "/drive/deck.fig" (google-drive/main).
// Reached through the broker under the caller the runtime stamped, by its connection key.
// Writes (including auto-created parent folders) flow through IStorage.Write / IStorage.OpenWrite,
// which enforces StorageWriteGate on every storage neuron. Nothing is kept between calls.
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
    {
        if (string.IsNullOrWhiteSpace(connectionKey)) { return WorkMount; }
        var parts = connectionKey.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
        var neuronType = parts.Length >= 2 ? parts[1] : parts[0];
        if (string.Equals(neuronType, LocalDiskNeuronType, StringComparison.OrdinalIgnoreCase)
            || string.Equals(neuronType, WindowsNeuronType, StringComparison.OrdinalIgnoreCase))
        {
            return LocalMount;
        }
        if (string.Equals(neuronType, DriveNeuronType, StringComparison.OrdinalIgnoreCase))
        {
            return DriveMount;
        }
        return WorkMount;
    }

    public static string DisplayPathOf(string connectionKey, Item item, IReadOnlyList<Item>? ancestors = null)
    {
        var mount = MountForConnection(connectionKey);
        var chain = ancestors ?? [];
        if (mount == WorkMount)
        {
            if (chain.Count == 0 && item.Kind == ItemKind.Folder)
            {
                return "/" + WorkMount;
            }
            var segments = chain.Skip(1).Select(static folder => folder.Name).Append(item.Name);
            return "/" + WorkMount + "/" + string.Join('/', segments);
        }

        var localSegments = chain.Select(static folder => folder.Name).Append(item.Name);
        return "/" + mount + "/" + string.Join('/', localSegments);
    }

    // Parses a VFS path into its canonical mount ("work", "local", or "drive") and mount-relative path.
    public static (string Mount, string Relative) ParsePath(string? path)
    {
        if (path is null) { throw new ArgumentNullException(nameof(path)); }
        if (path.Contains('\0', StringComparison.Ordinal)) { throw new ArgumentException("The path is not valid.", nameof(path)); }
        var text = path.Trim().Replace('\\', '/');
        var mount = WorkMount;
        if (text.StartsWith('/'))
        {
            text = text.TrimStart('/');
            var first = text.Split('/', 2)[0];
            if (string.Equals(first, WorkMount, StringComparison.OrdinalIgnoreCase))
            {
                mount = WorkMount;
                text = text.Length > first.Length ? text[(first.Length + 1)..] : "";
            }
            else if (string.Equals(first, LocalMount, StringComparison.OrdinalIgnoreCase))
            {
                mount = LocalMount;
                text = text.Length > first.Length ? text[(first.Length + 1)..] : "";
            }
            else if (string.Equals(first, DriveMount, StringComparison.OrdinalIgnoreCase))
            {
                mount = DriveMount;
                text = text.Length > first.Length ? text[(first.Length + 1)..] : "";
            }
        }
        text = text.Trim('/');
        if (text.Length == 0) { return (mount, ""); }
        return SafeRelativePath.TryParse(text, out var safe)
            ? (mount, safe.Value)
            : throw new ArgumentException("The path is not valid.", nameof(path));
    }

    // The workspace-relative form of a path: "" for the workspace itself. Refuses /local/ and /drive/ mounts.
    public static string Normalize(string? path)
    {
        var (mount, relative) = ParsePath(path);
        if (mount != WorkMount) { throw new ArgumentException($"'/{mount}' is not the workspace.", nameof(path)); }
        return relative;
    }

    // The canonical stored form ("/work/reports/q4.csv", "/local/...", "/drive/...").
    public static string Stored(string path)
    {
        var (mount, relative) = ParsePath(path);
        return Stored(mount, relative);
    }

    public static string Stored(string mount, string relative)
        => string.IsNullOrEmpty(relative) ? "/" + mount : "/" + mount + "/" + relative;

    // The stored form of the file at the path when there is one, else null.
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

        var neuronType = mount switch
        {
            LocalMount => LocalDiskNeuronType,
            DriveMount => DriveNeuronType,
            _ => WorkspaceNeuronType,
        };
        var prefix = brain.Value + "/" + neuronType + "/";
        var byType = connections.FirstOrDefault(connection => connection.ConnectionKey.StartsWith(prefix, StringComparison.Ordinal));
        if (byType is not null) { return (byType.ConnectionKey, byType.Capability); }

        if (mount == LocalMount)
        {
            var winPrefix = brain.Value + "/" + WindowsNeuronType + "/";
            var win = connections.FirstOrDefault(connection => connection.ConnectionKey.StartsWith(winPrefix, StringComparison.Ordinal));
            if (win is not null) { return (win.ConnectionKey, win.Capability); }
        }

        throw new InvalidOperationException($"This brain's {mount} storage is not available.");
    }

    // The item at the path, or null.
    public async Task<Item?> Find(string path, CancellationToken ct = default)
    {
        var (mount, relative) = ParsePath(path);
        var (_, storage) = await ResolveConnection(mount, ct).ConfigureAwait(true);
        return await Walk(storage, mount, relative, ct).ConfigureAwait(true);
    }

    // The items in the folder at the path (empty when there is none).
    public async Task<IReadOnlyList<Item>> List(string folder, CancellationToken ct = default)
    {
        var (mount, relative) = ParsePath(folder);
        var (_, storage) = await ResolveConnection(mount, ct).ConfigureAwait(true);
        return await Walk(storage, mount, relative, ct).ConfigureAwait(true) is { Kind: ItemKind.Folder } item
            ? await All(storage, item.Id, ct).ConfigureAwait(true)
            : [];
    }

    // Every file of the workspace whose name contains the text (the storage's own search), with its workspace path.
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
                // The path is the names of the folders above the file; the root's own name is not part of it.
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

    // Writes a file (auto-creating missing parent folders) through IStorage.Write / IStorage.OpenWrite (StorageWriteGate).
    public async Task<Item> Write(string path, ReadOnlyMemory<byte> content, ConflictPolicy conflict = ConflictPolicy.Overwrite, CancellationToken ct = default)
    {
        var (mount, relative) = ParsePath(path);
        if (relative.Length == 0) { throw new ArgumentException("The path names no file.", nameof(path)); }
        var slash = relative.LastIndexOf('/');
        var (folderPath, name) = slash < 0 ? ("", relative) : (relative[..slash], relative[(slash + 1)..]);
        var (_, storage) = await ResolveConnection(mount, ct).ConfigureAwait(true);
        var folder = await EnsureFolder(storage, mount, folderPath, ct).ConfigureAwait(true);
        if (await Child(storage, folder.Id, name, ct).ConfigureAwait(true) is { Kind: ItemKind.Folder }) { throw new ArgumentException("That path is a folder.", nameof(path)); }
        var plan = WritePlan.WriteFile(folder.Id, name, ReadOnlyMemory<byte>.Empty, conflict) with { Inline = null };
        await using var writer = await storage.OpenWrite(plan, ct).ConfigureAwait(true);
        await writer.Content.WriteAsync(content, ct).ConfigureAwait(true);
        var id = await writer.Commit(ct).ConfigureAwait(true);
        return await storage.Stat(id, ct).ConfigureAwait(true);
    }

    internal static async Task<Item?> Walk(IStorage storage, string mount, string relative, CancellationToken ct)
    {
        var roots = await storage.Roots(ct).ConfigureAwait(true);
        if (roots.Count == 0) { return null; }
        var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var startIndex = 0;
        Item current = roots[0];
        if (mount != WorkMount && segments.Length > 0)
        {
            var matchedRoot = roots.FirstOrDefault(root => string.Equals(root.Name, segments[0], StringComparison.OrdinalIgnoreCase));
            if (matchedRoot is not null)
            {
                current = matchedRoot;
                startIndex = 1;
            }
        }
        for (var i = startIndex; i < segments.Length; i++)
        {
            if (current.Kind != ItemKind.Folder) { return null; }
            if (await Child(storage, current.Id, segments[i], ct).ConfigureAwait(true) is not { } next) { return null; }
            current = next;
        }
        return current;
    }

    private static async Task<Item> EnsureFolder(IStorage storage, string mount, string folderPath, CancellationToken ct)
    {
        var roots = await storage.Roots(ct).ConfigureAwait(true);
        if (roots.Count == 0) { throw new DirectoryNotFoundException("The storage has no root folder."); }
        var segments = folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var startIndex = 0;
        Item current = roots[0];
        if (mount != WorkMount && segments.Length > 0)
        {
            var matchedRoot = roots.FirstOrDefault(root => string.Equals(root.Name, segments[0], StringComparison.OrdinalIgnoreCase));
            if (matchedRoot is not null)
            {
                current = matchedRoot;
                startIndex = 1;
            }
        }
        for (var i = startIndex; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (await Child(storage, current.Id, segment, ct).ConfigureAwait(true) is { } existing)
            {
                if (existing.Kind != ItemKind.Folder) { throw new ArgumentException("A path segment is a file, not a folder."); }
                current = existing;
                continue;
            }
            await storage.Write(WritePlan.CreateFolder(current.Id, segment, ConflictPolicy.Overwrite), ct).ConfigureAwait(true);
            Item? created = await Child(storage, current.Id, segment, ct).ConfigureAwait(true);
            for (var attempt = 0; attempt < 10 && created is not { Kind: ItemKind.Folder }; attempt++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20 * (attempt + 1)), ct).ConfigureAwait(true);
                created = await Child(storage, current.Id, segment, ct).ConfigureAwait(true);
            }
            current = created is { Kind: ItemKind.Folder }
                ? created
                : throw new DirectoryNotFoundException($"Could not create folder '{segment}'.");
        }
        return current;
    }

    internal static async Task<Item?> Child(IStorage storage, ItemId folder, string name, CancellationToken ct)
    {
        try
        {
            string? cursor = null;
            var scanned = 0;
            do
            {
                var page = await storage.List(folder, new ListQuery(Cursor: cursor, PageSize: 200), ct).ConfigureAwait(true);
                foreach (var item in page.Items)
                {
                    if (string.Equals(item.Name, name, StringComparison.Ordinal)) { return item; }
                }
                scanned += page.Items.Count;
                cursor = page.NextCursor;
            }
            while (cursor is not null && scanned < 10_000);
            return null;
        }
        catch (NotFound) { return null; }
    }

    private static async Task<IReadOnlyList<Item>> All(IStorage storage, ItemId folder, CancellationToken ct)
    {
        var items = new List<Item>();
        string? cursor = null;
        do
        {
            var page = await storage.List(folder, new ListQuery(Cursor: cursor, PageSize: 200), ct).ConfigureAwait(true);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null && items.Count < 10_000);
        return items;
    }
}
