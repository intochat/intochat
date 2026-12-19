using DigitalBrain.Capabilities.Storage;
using IntoChat.OS.Host.Primitives;
using Polly;

namespace IntoChat.OS.Modules.Apps;

internal static class BrainWorkspacePathOps
{
    private static readonly ResiliencePipeline<Item?> FolderVisibilityPipeline = new ResiliencePipelineBuilder<Item?>
    {
        TimeProvider = TimeProvider.System,
    }
    .AddRetry(new Polly.Retry.RetryStrategyOptions<Item?>
    {
        MaxRetryAttempts = 10,
        Delay = TimeSpan.FromMilliseconds(20),
        BackoffType = DelayBackoffType.Linear,
        ShouldHandle = new PredicateBuilder<Item?>().HandleResult(item => item is not { Kind: ItemKind.Folder }),
    })
    .Build();

    public static string MountForConnection(string? connectionKey)
    {
        if (string.IsNullOrWhiteSpace(connectionKey)) { return BrainWorkspaceFiles.WorkMount; }
        var parts = connectionKey.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
        var neuronType = parts.Length >= 2 ? parts[1] : parts[0];
        if (string.Equals(neuronType, "local-disk", StringComparison.OrdinalIgnoreCase)
            || string.Equals(neuronType, "windows", StringComparison.OrdinalIgnoreCase))
        {
            return BrainWorkspaceFiles.LocalMount;
        }
        return string.Equals(neuronType, "google-drive", StringComparison.OrdinalIgnoreCase)
            ? BrainWorkspaceFiles.DriveMount
            : BrainWorkspaceFiles.WorkMount;
    }

    public static string DisplayPathOf(string connectionKey, Item item, IReadOnlyList<Item>? ancestors = null)
    {
        var mount = MountForConnection(connectionKey);
        var chain = ancestors ?? [];
        if (mount == BrainWorkspaceFiles.WorkMount)
        {
            if (chain.Count == 0 && item.Kind == ItemKind.Folder) { return "/" + BrainWorkspaceFiles.WorkMount; }
            var segments = chain.Skip(1).Select(static folder => folder.Name).Append(item.Name);
            return "/" + BrainWorkspaceFiles.WorkMount + "/" + string.Join('/', segments);
        }
        return "/" + mount + "/" + string.Join('/', chain.Select(static folder => folder.Name).Append(item.Name));
    }

    public static (string Mount, string Relative) ParsePath(string? path)
    {
        if (path is null) { throw new ArgumentNullException(nameof(path)); }
        if (path.Contains('\0', StringComparison.Ordinal)) { throw new ArgumentException("The path is not valid.", nameof(path)); }
        var text = path.Trim().Replace('\\', '/');
        var mount = BrainWorkspaceFiles.WorkMount;
        if (text.StartsWith('/'))
        {
            (mount, text) = SplitLeadingMount(text.TrimStart('/'));
        }
        text = text.Trim('/');
        if (text.Length == 0) { return (mount, ""); }
        return SafeRelativePath.TryParse(text, out var safe) ? (mount, safe.Value) : throw new ArgumentException("The path is not valid.", nameof(path));
    }

    public static string Normalize(string? path)
    {
        var (mount, relative) = ParsePath(path);
        return mount == BrainWorkspaceFiles.WorkMount ? relative : throw new ArgumentException($"'/{mount}' is not the workspace.", nameof(path));
    }

    public static string Stored(string path)
    {
        var (mount, relative) = ParsePath(path);
        return Stored(mount, relative);
    }

    public static string Stored(string mount, string relative)
        => string.IsNullOrEmpty(relative) ? "/" + mount : "/" + mount + "/" + relative;

    public static async Task<Item?> Walk(IStorage storage, string mount, string relative, CancellationToken ct)
    {
        var roots = await storage.Roots(ct).ConfigureAwait(true);
        if (roots.Count == 0) { return null; }
        var (current, segments, startIndex) = SelectStartingRoot(roots, mount, relative);
        for (var i = startIndex; i < segments.Length; i++)
        {
            if (current.Kind != ItemKind.Folder) { return null; }
            if (await Child(storage, current.Id, segments[i], ct).ConfigureAwait(true) is not { } next) { return null; }
            current = next;
        }
        return current;
    }

    public static async Task<Item> EnsureFolder(IStorage storage, string mount, string folderPath, CancellationToken ct)
    {
        var roots = await storage.Roots(ct).ConfigureAwait(true);
        if (roots.Count == 0) { throw new DirectoryNotFoundException("The storage has no root folder."); }
        var (current, segments, startIndex) = SelectStartingRoot(roots, mount, folderPath);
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
            var created = await FolderVisibilityPipeline.ExecuteAsync(
                async token => await Child(storage, current.Id, segment, token).ConfigureAwait(true), ct).ConfigureAwait(true);
            current = created is { Kind: ItemKind.Folder } ? created : throw new DirectoryNotFoundException($"Could not create folder '{segment}'.");
        }
        return current;
    }

    public static async Task<Item?> Child(IStorage storage, ItemId folder, string name, CancellationToken ct)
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

    public static async Task<IReadOnlyList<Item>> All(IStorage storage, ItemId folder, CancellationToken ct)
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

    private static (string Mount, string Remainder) SplitLeadingMount(string text)
    {
        var first = text.Split('/', 2)[0];
        var mount = BrainWorkspaceFiles.WorkMount;
        if (string.Equals(first, BrainWorkspaceFiles.WorkMount, StringComparison.OrdinalIgnoreCase)) { mount = BrainWorkspaceFiles.WorkMount; }
        else if (string.Equals(first, BrainWorkspaceFiles.LocalMount, StringComparison.OrdinalIgnoreCase)) { mount = BrainWorkspaceFiles.LocalMount; }
        else if (string.Equals(first, BrainWorkspaceFiles.DriveMount, StringComparison.OrdinalIgnoreCase)) { mount = BrainWorkspaceFiles.DriveMount; }
        else { return (mount, text); }
        return (mount, text.Length > first.Length ? text[(first.Length + 1)..] : "");
    }

    private static (Item Current, string[] Segments, int StartIndex) SelectStartingRoot(IReadOnlyList<Item> roots, string mount, string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (mount != BrainWorkspaceFiles.WorkMount && segments.Length > 0)
        {
            var matchedRoot = roots.FirstOrDefault(root => string.Equals(root.Name, segments[0], StringComparison.OrdinalIgnoreCase));
            if (matchedRoot is not null) { return (matchedRoot, segments, 1); }
        }
        return (roots[0], segments, 0);
    }
}
