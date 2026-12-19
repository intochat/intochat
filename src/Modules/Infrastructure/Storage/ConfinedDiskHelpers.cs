using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.LocalDisk;

internal sealed partial class ConfinedDiskStorage
{
    private (LocalRoot Root, string FullPath) Full(IReadOnlyList<LocalRoot> roots, ItemId id)
    {
        var (root, full) = ResolveItemId(id, roots);
        return IsPrivateOrHidden(root.Path, full, out var isPrivate)
            ? throw (isPrivate ? new Denied(id) : new NotFound(id))
            : (root, full);
    }

    private static void Recheck(IReadOnlyList<LocalRoot> roots, string path, ItemId? id)
    {
        try
        {
            var full = PathConfinement.Resolve([.. roots.Select(static root => root.Path)], path);
            if (roots.All(root => !Under(root.Path, full))) { throw new Denied(id); }
        }
        catch (ConfinementDenied error) { throw new Denied(id, error); }
    }

    private string Folder(IReadOnlyList<LocalRoot> roots, ItemId? id)
    {
        if (id is not { } folder) { throw new Unsupported(null); }
        var (_, path) = Full(roots, folder);
        return !Directory.Exists(path) ? throw (Exists(path) ? new Unsupported(id) : new NotFound(id)) : path;
    }

    private string Safe(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !SafeRelativePath.TryParse(name, out var safe) || safe.Value.Contains('/'))
        {
            throw new ArgumentException("The storage plan is invalid.");
        }
        if (name.EndsWith(PartialSuffix, PathComparison) || name.Equals(_shape.TrashFolderName, PathComparison)
            || _shape.HiddenName?.Invoke(name) == true || name.EndsWith('.') || name.EndsWith(' ')
            || name.Any(static c => c < 32 || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal)))
        {
            throw new Denied(null);
        }
        return safe.Value;
    }

    private static string Place(string destination, ConflictPolicy policy, string? source, ItemId? id)
    {
        if ((source is not null && string.Equals(source, destination, PathComparison)) || !Exists(destination) || policy == ConflictPolicy.Overwrite)
        {
            return destination;
        }
        if (policy == ConflictPolicy.Fail) { throw new Conflict(id); }
        var directory = Path.GetDirectoryName(destination)!;
        var stem = Path.GetFileNameWithoutExtension(destination);
        var extension = Path.GetExtension(destination);
        for (var index = 2; index < 1000; index++)
        {
            var candidate = Path.Combine(directory, $"{stem} ({index}){extension}");
            if (!Exists(candidate)) { return candidate; }
        }
        throw new Conflict(id);
    }

    private void Trash(IReadOnlyList<LocalRoot> roots, string source)
    {
        var root = RootContaining(roots, source);
        var trash = Path.Combine(root.Path, _shape.TrashFolderName);
        PathConfinement.RequireNoLinks(trash);
        _ = Directory.CreateDirectory(trash);
        MovePath(source, Path.Combine(trash, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(source)), overwrite: false);
    }

    private static void DeletePath(string path)
    {
        if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); }
        else if (File.Exists(path)) { File.Delete(path); }
    }

    private static void CopyPath(string source, string destination, bool overwrite)
    {
        PathConfinement.RequireNoLinks(source);
        if (overwrite && Exists(destination) && !string.Equals(source, destination, PathComparison)) { DeletePath(destination); }
        if (File.Exists(source)) { File.Copy(source, destination, overwrite: false); return; }
        _ = Directory.CreateDirectory(destination);
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos().Where(static e => !e.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            CopyPath(entry.FullName, Path.Combine(destination, entry.Name), overwrite: false);
        }
    }

    private static void MovePath(string source, string destination, bool overwrite)
    {
        if (overwrite && Exists(destination) && !string.Equals(source, destination, PathComparison)) { DeletePath(destination); }
        if (Directory.Exists(source)) { Directory.Move(source, destination); }
        else { File.Move(source, destination, overwrite: false); }
    }

    private static string Partial(string destination)
        => Path.Combine(Path.GetDirectoryName(destination)!, "." + Path.GetFileName(destination) + "." + Guid.NewGuid().ToString("N")[..12] + PartialSuffix);

    private void Walk(IReadOnlyList<LocalRoot> roots, LocalRoot root, string directory, string relative, int depth, string text, HashSet<string> visited, List<Item> found, CancellationToken ct)
    {
        if ((_shape.SearchDepth is { } maxDepth && depth > maxDepth) || (_shape.SearchCap is { } cap && found.Count >= cap)) { return; }
        ct.ThrowIfCancellationRequested();
        if (!visited.Add(directory)) { return; }
        Recheck(roots, directory, null);
        IEnumerable<FileSystemInfo> entries;
        try { entries = [.. new DirectoryInfo(directory).EnumerateFileSystemInfos()]; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            DebugDirectoryWalkSkipped(_logger, directory, ex);
            return;
        }
        WalkEntries(roots, root, relative, depth, text, visited, found, entries, ct);
    }

    private void WalkEntries(IReadOnlyList<LocalRoot> roots, LocalRoot root, string relative, int depth, string text, HashSet<string> visited, List<Item> found, IEnumerable<FileSystemInfo> entries, CancellationToken ct)
    {
        foreach (var entry in entries)
        {
            if (!Visible(entry.Name) || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) { continue; }
            ct.ThrowIfCancellationRequested();
            var child = relative.Length == 0 ? entry.Name : relative + "/" + entry.Name;
            if (entry.Name.Contains(text, StringComparison.OrdinalIgnoreCase) && (_shape.SearchCap is not { } limit || found.Count < limit))
            {
                found.Add(ItemOf(root, child));
            }
            if (entry is DirectoryInfo && (_shape.SearchDepth is not { } depthLimit || depth < depthLimit))
            {
                Walk(roots, root, entry.FullName, child, depth + 1, text, visited, found, ct);
            }
        }
    }

    private Item ItemOf(IReadOnlyList<LocalRoot> roots, LocalRoot root, FileSystemInfo entry)
    {
        var folder = entry is DirectoryInfo;
        var flags = folder
            ? IsRoot(roots, entry.FullName) ? ItemFlags.Read | ItemFlags.Search | ItemFlags.Write | ItemFlags.CreateFolder : Offered
            : Offered & ~(ItemFlags.Search | ItemFlags.CreateFolder);
        long? size = entry is FileInfo file ? file.Length : null;
        return new Item(EncodeItemId(root, entry.FullName), folder ? Name(entry.FullName) : entry.Name, folder ? ItemKind.Folder : ItemKind.File, size, entry.LastWriteTimeUtc, flags);
    }

    private Item ItemOf(LocalRoot root, string relative)
    {
        var path = relative.Length == 0 ? root.Path : Join(root.Path, relative);
        var folder = Directory.Exists(path);
        var flags = relative.Length == 0 ? ItemFlags.Read | ItemFlags.Search | ItemFlags.Write | ItemFlags.CreateFolder
            : folder ? Offered : Offered & ~(ItemFlags.Search | ItemFlags.CreateFolder);
        long? size = !folder && File.Exists(path) ? new FileInfo(path).Length : null;
        DateTimeOffset? modified = Directory.Exists(path) || File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
        return new Item(EncodeItemId(root, path), relative.Length == 0 ? Name(root.Path) : Path.GetFileName(path), folder ? ItemKind.Folder : ItemKind.File, size, modified, flags);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping unreadable directory '{Directory}' during search.")]
    private static partial void DebugDirectoryWalkSkipped(ILogger logger, string directory, Exception exception);
}
