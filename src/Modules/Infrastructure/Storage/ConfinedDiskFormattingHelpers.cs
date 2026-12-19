using System.Globalization;
using System.Text;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.LocalDisk;

internal sealed partial class ConfinedDiskStorage
{
    internal static LocalRoot RootContaining(IReadOnlyList<LocalRoot> roots, string full)
    {
        LocalRoot? best = null;
        foreach (var root in roots)
        {
            if (Under(root.Path, full) && (best is null || root.Path.Length > best.Path.Length)) { best = root; }
        }
        return best ?? throw new Denied(null);
    }

    private static bool IsRoot(IReadOnlyList<LocalRoot> roots, string path)
    {
        var normalized = PathConfinement.Normalize(path);
        return roots.Any(root => string.Equals(PathConfinement.Normalize(root.Path), normalized, PathComparison));
    }

    internal static bool Under(string root, string full) => PathConfinement.IsInside(full, root, PathConfinement.Current);

    private bool IsPrivateOrHidden(string root, string full, out bool isPrivate)
    {
        foreach (var part in Relative(root, full).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (IsPrivateName(part)) { isPrivate = true; return true; }
            if (_shape.HiddenName?.Invoke(part) == true) { isPrivate = false; return true; }
        }
        isPrivate = false;
        return false;
    }

    private bool IsPrivateName(string name)
        => name.Equals(_shape.TrashFolderName, PathComparison) || name.EndsWith(PartialSuffix, PathComparison);

    private bool Visible(string name)
        => !IsPrivateName(name) && _shape.HiddenName?.Invoke(name) != true;

    private void RequireRoom(IReadOnlyList<LocalRoot> roots, long adding, long replaced, ItemId? id)
    {
        if (_shape.MaxStorageBytes is { } max && UsedBytes(roots) - replaced + adding > max) { throw new QuotaExceeded(id); }
    }

    private static long UsedBytes(IReadOnlyList<LocalRoot> roots)
    {
        long used = 0;
        var opts = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        foreach (var root in roots.Where(static r => Directory.Exists(r.Path)))
        {
            foreach (var file in new DirectoryInfo(root.Path).EnumerateFiles("*", opts))
            {
                if (!file.Name.EndsWith(PartialSuffix, PathComparison)) { used += file.Length; }
            }
        }
        return used;
    }

    private static long SizeOf(string path)
        => File.Exists(path)
            ? new FileInfo(path).Length
            : new DirectoryInfo(path).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(static file => file.Length);

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static string Join(string root, string relative)
        => string.IsNullOrWhiteSpace(relative) ? root : SafeRelativePath.Parse(relative).ResolveUnder(root);

    internal static string Relative(string root, string full)
    {
        if (string.Equals(root, full, PathComparison)) { return string.Empty; }
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var rel = full[prefix.Length..].Replace(Path.DirectorySeparatorChar, '/');
        return SafeRelativePath.TryParse(rel, out var safe) ? safe.Value : rel;
    }

    private static string Name(string path)
        => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

    private static string ETag(FileInfo file)
        => string.Create(CultureInfo.InvariantCulture, $"{file.LastWriteTimeUtc.Ticks:x}-{file.Length:x}");

    private static string ContentType(string path) => Path.GetExtension(path).ToUpperInvariant() switch
    {
        ".TXT" or ".LOG" or ".MD" or ".CSV" => "text/plain",
        ".JSON" => "application/json",
        ".HTML" or ".HTM" => "text/html",
        ".PDF" => "application/pdf",
        ".PNG" => "image/png",
        ".JPG" or ".JPEG" => "image/jpeg",
        ".GIF" => "image/gif",
        _ => "application/octet-stream",
    };

    private static List<Item> Sorted(IEnumerable<Item> items, DigitalBrain.Capabilities.Storage.SortKey sort, bool descending)
    {
        var ordered = sort switch
        {
            DigitalBrain.Capabilities.Storage.SortKey.Name => items.OrderBy(static item => item.Name, StringComparer.OrdinalIgnoreCase),
            DigitalBrain.Capabilities.Storage.SortKey.Modified => items.OrderBy(static item => item.Modified),
            DigitalBrain.Capabilities.Storage.SortKey.Size => items.OrderBy(static item => item.Size ?? -1),
            _ => items.OrderBy(static item => item.Kind == ItemKind.Folder ? 0 : 1).ThenBy(static item => item.Name, StringComparer.OrdinalIgnoreCase),
        };
        var list = ordered.ThenBy(static item => item.Name, StringComparer.Ordinal).ToList();
        if (descending) { list.Reverse(); }
        return list;
    }

    private static Page<Item> Cut(List<Item> all, string? cursor, int pageSize)
    {
        var offset = 0;
        if (cursor is { Length: > 0 })
        {
            try { offset = int.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(cursor)), NumberStyles.None, CultureInfo.InvariantCulture); }
            catch (Exception ex) when (ex is FormatException or OverflowException) { offset = 0; }
            offset = Math.Clamp(offset, 0, all.Count);
        }
        var end = Math.Min(all.Count, offset + pageSize);
        return new Page<Item>([.. all.Skip(offset).Take(end - offset)], end < all.Count ? Convert.ToBase64String(Encoding.UTF8.GetBytes(end.ToString(CultureInfo.InvariantCulture))) : null);
    }

    private static string IoCode(IOException error) => (error.HResult & 0xffff) is 0x70 or 0x27 ? "quota-exceeded" : "unavailable";

    private static T Guard<T>(ItemId? id, Func<T> body)
    {
        try { return body(); }
        catch (StorageException) { throw; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { throw new NotFound(id, error); }
        catch (UnauthorizedAccessException error) { throw new Denied(id, error); }
        catch (IOException error) when (IoCode(error) == "quota-exceeded") { throw new QuotaExceeded(id, error); }
        catch (IOException error) { throw new Unavailable(id, error); }
    }

    private void Cleanup(string stage)
    {
        try { if (File.Exists(stage)) { File.Delete(stage); } }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { WarnStagingCleanup(_logger, error); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Storage staging cleanup could not finish.")]
    private static partial void WarnStagingCleanup(ILogger logger, Exception exception);
}
