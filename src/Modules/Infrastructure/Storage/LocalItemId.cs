using System.Text;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Modules.LocalDisk;

internal enum DiskItemIdKind
{
    LocalDisk,
    WindowsPath,
}

internal static class LocalItemId
{
    internal const string Prefix = "ld:";

    internal static ItemId Of(string rootId, string relative)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootId);
        var text = rootId + ":" + (relative ?? "").Replace('\\', '/');
        return new ItemId(Prefix + Base64Url(Encoding.UTF8.GetBytes(text)));
    }

    internal static (string RootId, string Relative) Read(ItemId id)
    {
        if (id.Value is not { } value || !value.StartsWith(Prefix, StringComparison.Ordinal)) { throw new NotFound(id); }
        string text;
        try { text = Encoding.UTF8.GetString(Base64UrlDecode(value[Prefix.Length..])); }
        catch (FormatException) { throw new NotFound(id); }
        var colon = text.IndexOf(':');
        if (colon <= 0) { throw new NotFound(id); }
        var rootId = text[..colon];
        var relative = text[(colon + 1)..];
        if (rootId.Length == 0) { throw new NotFound(id); }
        if (Hostile(relative)) { throw new Denied(id); }
        return (rootId, relative);
    }

    internal static bool Hostile(string relative)
        => relative.Length != 0 && !SafeRelativePath.TryParse(relative, out _);

    internal static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] Base64UrlDecode(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
        return Convert.FromBase64String(padded);
    }
}

internal static class LocalDiskIdCodec
{
    public static ItemId Encode(LocalRoot root, string fullPath)
        => LocalItemId.Of(root.Id, ConfinedDiskStorage.Relative(root.Path, fullPath));

    public static (LocalRoot Root, string FullPath) Resolve(ItemId id, IReadOnlyList<LocalRoot> roots)
    {
        var (rootId, relative) = LocalItemId.Read(id);
        var root = roots.FirstOrDefault(candidate => candidate.Id == rootId) ?? throw new NotFound(id);
        var combined = ResolveCombinedPath(id, root, relative);
        try
        {
            var full = PathConfinement.Resolve([.. roots.Select(candidate => candidate.Path)], combined);
            return !ConfinedDiskStorage.Under(root.Path, full) ? throw new Denied(id) : (root, full);
        }
        catch (Exception error) when (error is ConfinementDenied or UnauthorizedAccessException)
        {
            throw new Denied(id, error);
        }
    }

    private static string ResolveCombinedPath(ItemId id, LocalRoot root, string relative)
    {
        if (relative.Length == 0)
        {
            return root.Path;
        }

        if (!SafeRelativePath.TryParse(relative, out var safeRel))
        {
            throw new Denied(id);
        }

        try
        {
            return safeRel.ResolveUnder(root.Path);
        }
        catch (InvalidOperationException error)
        {
            throw new Denied(id, error);
        }
    }
}

internal static class WindowsPathIdCodec
{
    internal const string Prefix = "w:";

    internal static ItemId Of(string fullPath)
        => new(Prefix + LocalItemId.Base64Url(Encoding.UTF8.GetBytes(fullPath)));

    public static ItemId Encode(string fullPath)
        => Of(PathConfinement.Normalize(fullPath));

    public static (LocalRoot Root, string FullPath) Resolve(ItemId id, IReadOnlyList<LocalRoot> roots)
    {
        if (id.Value is not { } value || !value.StartsWith(Prefix, StringComparison.Ordinal)) { throw new NotFound(id); }
        string path;
        try { path = Encoding.UTF8.GetString(LocalItemId.Base64UrlDecode(value[Prefix.Length..])); }
        catch (FormatException) { throw new NotFound(id); }
        if (string.IsNullOrWhiteSpace(path)) { throw new NotFound(id); }
        try
        {
            var full = PathConfinement.Resolve([.. roots.Select(static candidate => candidate.Path)], path);
            return (ConfinedDiskStorage.RootContaining(roots, full), full);
        }
        catch (Exception error) when (error is ConfinementDenied or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new Denied(id, error);
        }
    }
}
