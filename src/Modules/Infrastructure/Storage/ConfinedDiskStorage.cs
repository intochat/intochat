using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.LocalDisk;

internal sealed partial record LocalRoot(string Id, string Path)
{
    internal static LocalRoot FromPath(string path) => new(path, path);
}

internal sealed partial record ConfinedDiskShape(
    string Label,
    string Kind,
    DiskItemIdKind IdKind = DiskItemIdKind.LocalDisk,
    string TrashFolderName = ConfinedDiskStorage.DefaultTrashName,
    long? MaxStorageBytes = null,
    Func<string, bool>? HiddenName = null,
    bool IncludeETag = false,
    int? SearchDepth = 6,
    int? SearchCap = 500)
{
    internal static ConfinedDiskShape ThisComputer { get; } = new("This computer", "local-disk");

    internal static ConfinedDiskShape Windows { get; } = new(
        Label: "This PC",
        Kind: "windows",
        IdKind: DiskItemIdKind.WindowsPath,
        TrashFolderName: ".intochat-trash",
        IncludeETag: true,
        SearchDepth: null,
        SearchCap: null);

    internal static ConfinedDiskShape Workspace(long? maxStorageBytes, Func<string, bool>? hiddenName)
        => new("Workspace", CloudModule.WorkspaceNeuronType, MaxStorageBytes: maxStorageBytes, HiddenName: hiddenName);
}

internal sealed partial class ConfinedDiskStorage : IStorage
{
    internal const string DefaultTrashName = ".localdisk-trash";
    internal const string PartialSuffix = ".intochat-partial";
    internal const long MaxWriteBytes = 64L * 1024 * 1024;
    private const ItemFlags Offered = ItemFlags.Read | ItemFlags.Search | ItemFlags.Write | ItemFlags.CreateFolder
        | ItemFlags.Copy | ItemFlags.Move | ItemFlags.Rename | ItemFlags.Trash | ItemFlags.Delete;

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly Func<IReadOnlyList<LocalRoot>> _roots;
    private readonly IOperations? _operations;
    private readonly Func<string, VolumeRow?> _forPath;
    private readonly ConfinedDiskCoordinator? _coordinator;
    private readonly ConfinedDiskShape _shape;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _ownGate = new(1, 1);

    internal ConfinedDiskStorage(
        Func<IReadOnlyList<LocalRoot>> currentRoots,
        IOperations? operations = null,
        Func<string, VolumeRow?>? forPath = null,
        ConfinedDiskCoordinator? coordinator = null,
        ConfinedDiskShape? shape = null,
        ILogger? logger = null)
    {
        _roots = currentRoots ?? throw new ArgumentNullException(nameof(currentRoots));
        _operations = operations;
        _forPath = forPath ?? (logger is null ? DriveVolumeSource.Instance.ForPath : new DriveVolumeSource(logger).ForPath);
        _coordinator = coordinator;
        _shape = shape ?? ConfinedDiskShape.ThisComputer;
        _logger = logger ?? NullLogger<ConfinedDiskStorage>.Instance;
    }

    internal ConfinedDiskStorage(
        IReadOnlyList<LocalRoot> roots,
        IOperations? operations = null,
        Func<string, VolumeRow?>? forPath = null,
        ConfinedDiskCoordinator? coordinator = null,
        ConfinedDiskShape? shape = null,
        ILogger? logger = null)
        : this(() => roots, operations, forPath, coordinator, shape, logger)
    {
        ArgumentNullException.ThrowIfNull(roots);
    }

    private IReadOnlyList<LocalRoot> CurrentRoots() => _roots();

    private ItemId EncodeItemId(LocalRoot root, string fullPath)
        => _shape.IdKind == DiskItemIdKind.WindowsPath
            ? WindowsPathIdCodec.Encode(fullPath)
            : LocalDiskIdCodec.Encode(root, fullPath);

    private (LocalRoot Root, string FullPath) ResolveItemId(ItemId id, IReadOnlyList<LocalRoot> roots)
        => _shape.IdKind == DiskItemIdKind.WindowsPath
            ? WindowsPathIdCodec.Resolve(id, roots)
            : LocalDiskIdCodec.Resolve(id, roots);

    public Task<StorageDescriptor> Describe(CancellationToken ct = default)
    {
        var roots = CurrentRoots();
        var quota = _shape.MaxStorageBytes is { } max
            ? Quota.Known(Math.Min(UsedBytes(roots), max), max)
            : LocalVolumes.QuotaFor([.. roots.Select(root => root.Path)], _forPath);
        return Task.FromResult(new StorageDescriptor(_shape.Label, _shape.Kind, quota, Offered));
    }

    public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
    {
        var roots = CurrentRoots();
        return Task.FromResult<IReadOnlyList<Item>>([.. roots.Where(root => Directory.Exists(root.Path)).Select(root => ItemOf(root, ""))]);
    }

    public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var roots = CurrentRoots();
        var (root, path) = Full(roots, folder);
        return Task.FromResult(Guard(folder, () =>
        {
            if (!Directory.Exists(path))
            {
                throw File.Exists(path) ? new Unsupported(folder) : new NotFound(folder);
            }

            ct.ThrowIfCancellationRequested();
            var items = new DirectoryInfo(path).EnumerateFileSystemInfos()
                .Where(entry => Visible(entry.Name) && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .Select(entry => ItemOf(roots, root, entry));
            return Cut(Sorted(items, query.Sort, query.Descending), query.Cursor, query.PageSize);
        }));
    }

    public Task<Item> Stat(ItemId id, CancellationToken ct = default)
    {
        var roots = CurrentRoots();
        var (root, path) = Full(roots, id);
        return Task.FromResult(Guard(id, () =>
            Directory.Exists(path) ? ItemOf(roots, root, new DirectoryInfo(path))
            : File.Exists(path) ? ItemOf(roots, root, new FileInfo(path))
            : throw new NotFound(id)));
    }

    public async Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
    {
        var (_, path) = Full(CurrentRoots(), id);
        await using var stream = await OpenRead(id, range, ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.Content.CopyToAsync(buffer, ct).ConfigureAwait(false);
        return new Content(buffer.ToArray(), stream.ContentType, new FileInfo(path).Length);
    }

    public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var roots = CurrentRoots();
        var starts = query.Within is { } within
            ? [Full(roots, within)]
            : roots.Where(root => Directory.Exists(root.Path)).Select(root => (Root: root, FullPath: root.Path)).ToArray();
        return Task.FromResult(Guard(query.Within, () => SearchStarts(roots, starts, query, ct)));
    }

    public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
    {
        var roots = CurrentRoots();
        var (root, path) = Full(roots, id);
        return Task.FromResult(Guard(id, () => BuildAncestors(root, path, id)));
    }

    public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
    {
        var roots = CurrentRoots();
        var (_, path) = Full(roots, item);
        return Task.FromResult(Guard(item, () => OpenReadStream(roots, item, path, range)));
    }

    private Page<Item> SearchStarts(IReadOnlyList<LocalRoot> roots, (LocalRoot Root, string FullPath)[] starts, SearchQuery query, CancellationToken ct)
    {
        var found = new List<Item>();
        var visited = new HashSet<string>(PathComparer);
        foreach (var (root, startPath) in starts)
        {
            Walk(roots, root, startPath, Relative(root.Path, startPath), 0, query.Text, visited, found, ct);
            if (_shape.SearchCap is { } cap && found.Count >= cap)
            {
                break;
            }
        }

        return Cut(Sorted(found, SortKey.FolderThenName, descending: false), query.Cursor, query.PageSize);
    }

    private IReadOnlyList<Item> BuildAncestors(LocalRoot root, string path, ItemId id)
    {
        if (!Exists(path))
        {
            throw new NotFound(id);
        }

        var relative = Relative(root.Path, path);
        if (relative.Length == 0)
        {
            return [];
        }

        var chain = new List<Item> { ItemOf(root, "") };
        var parts = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var walked = "";
        for (var index = 0; index < parts.Length - 1; index++)
        {
            walked = walked.Length == 0 ? parts[index] : walked + "/" + parts[index];
            chain.Add(ItemOf(root, walked));
        }

        return chain;
    }

    private StorageReadStream OpenReadStream(IReadOnlyList<LocalRoot> roots, ItemId item, string path, ByteRange? range)
    {
        if (Directory.Exists(path))
        {
            throw new Unsupported(item);
        }

        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new NotFound(item);
        }

        Recheck(roots, path, item);
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        var offset = Math.Min(range?.Offset ?? 0, file.Length);
        var length = range?.Length is { } wanted ? Math.Min(wanted, file.Length - offset) : file.Length - offset;
        _ = stream.Seek(offset, SeekOrigin.Begin);
        Stream content = range is null ? stream : new BoundedStream(stream, length);
        return new StorageReadStream(content, length, ContentType(path), _shape.IncludeETag ? ETag(file) : null, range is null && stream.CanSeek, file.LastWriteTimeUtc);
    }
}
