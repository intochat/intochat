using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DigitalBrain.Capabilities.Storage.Confinement;

public enum PathFlavor
{
    Windows,
    Unix,
}

public static class PathConfinement
{
    public const int ModelLengthLimit = 32_000;

    public static PathFlavor Current => OperatingSystem.IsWindows() ? PathFlavor.Windows : PathFlavor.Unix;
    public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static string Resolve(IReadOnlyList<string> roots, string relativeOrRooted)
        => Resolve(roots, relativeOrRooted, Current, osStateDir: null, secretsDir: null);

    public static string Resolve(IReadOnlyList<string> roots, string relativeOrRooted, PathFlavor flavor)
        => Resolve(roots, relativeOrRooted, flavor, osStateDir: null, secretsDir: null);

    public static string Resolve(IReadOnlyList<string> roots, string relativeOrRooted, PathFlavor flavor, string? osStateDir, string? secretsDir)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var full = Prepare(roots, relativeOrRooted, flavor);
        return Finish(roots, full, flavor, osStateDir, secretsDir, walkLinks: flavor == Current);
    }

    public static string Containing(IReadOnlyList<string> roots, string full) => Containing(roots, full, Current);

    public static string Containing(IReadOnlyList<string> roots, string full, PathFlavor flavor)
    {
        ArgumentNullException.ThrowIfNull(roots);
        string? best = null;
        foreach (var root in roots)
        {
            var norm = LexicalPathConfinement.NormRoot(root, flavor);
            if (IsInside(full, norm, flavor) && (best is null || norm.Length > best.Length)) { best = norm; }
        }
        return best ?? throw new ConfinementDenied(ConfinementReason.Outside);
    }

    public static string ResolveForCreate(IReadOnlyList<string> roots, string parentRelative, string name, PathFlavor flavor)
        => ResolveForCreate(roots, parentRelative, name, flavor, osStateDir: null, secretsDir: null);

    public static string ResolveForCreate(IReadOnlyList<string> roots, string parentRelative, string name, PathFlavor flavor, string? osStateDir, string? secretsDir)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name.Contains('\\') || name is "." or "..") { throw new ConfinementDenied(ConfinementReason.Name); }
        var parent = Resolve(roots, parentRelative, flavor, osStateDir, secretsDir);
        var leaf = flavor == PathFlavor.Windows ? name.TrimEnd(' ', '.') : name;
        if (leaf.Length == 0) { throw new ConfinementDenied(ConfinementReason.Name); }
        LexicalPathConfinement.RejectSegment(leaf, flavor);
        var sep = LexicalPathConfinement.Sep(flavor);
        return Finish(roots, parent.EndsWith(sep) ? parent + leaf : parent + sep + leaf, flavor, osStateDir, secretsDir, walkLinks: false);
    }

    public static void RequireNoLinks(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) { throw new ConfinementDenied(ConfinementReason.Empty); }
        var full = Normalize(path);
        var current = Path.GetPathRoot(full) ?? full;
        foreach (var part in Rest(full, current))
        {
            current = Path.Combine(current, part);
            if (!Exists(current)) { break; }
            if (Info(current).ResolveLinkTarget(returnFinalTarget: true) is not null) { throw new ConfinementDenied(ConfinementReason.LinkEscape); }
        }
    }

    public static string ResolveUnder(string root, string relative, bool refuseLinks)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relative)) { throw new ConfinementDenied(ConfinementReason.Empty); }
        if (relative.Any(static ch => ch < ' ' || ch == '\u007f')) { throw new ConfinementDenied(ConfinementReason.Control); }
        var rootFull = Normalize(root);
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(rootFull, relative))); }
        catch (PathTooLongException) { throw new ConfinementDenied(ConfinementReason.TooLong); }
        catch (ArgumentException) { throw new ConfinementDenied(ConfinementReason.Name); }
        if (!IsInside(full, rootFull) || string.Equals(full, rootFull, LexicalPathConfinement.Comparison(Current))) { throw new ConfinementDenied(ConfinementReason.Outside); }
        if (refuseLinks) { RequireNoLinksBelow(rootFull, full); }
        return full;
    }

    public static bool TryNormalizeRelative(string? raw, [NotNullWhen(true)] out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains('\0', StringComparison.Ordinal)) { return false; }
        var candidate = raw.Trim().Replace('\\', '/');
        while (candidate.StartsWith("./", StringComparison.Ordinal)) { candidate = candidate[2..]; }
        if (candidate.Length == 0 || candidate.StartsWith('/') || candidate.Contains(':', StringComparison.Ordinal)) { return false; }
        if (candidate.Split('/').Any(static segment => segment.Length == 0 || segment is "." or "..")) { return false; }
        normalized = candidate;
        return true;
    }

    public static bool IsInside(string full, string root)
    {
        ArgumentNullException.ThrowIfNull(full);
        ArgumentNullException.ThrowIfNull(root);
        return IsInside(Normalize(full), Normalize(root), Current);
    }

    public static bool IsInside(string full, string root, PathFlavor flavor)
    {
        var compare = LexicalPathConfinement.Comparison(flavor);
        full = LexicalPathConfinement.TrimSep(full, flavor);
        root = LexicalPathConfinement.TrimSep(root, flavor);
        if (string.Equals(full, root, compare)) { return true; }
        var sep = LexicalPathConfinement.Sep(flavor);
        return full.StartsWith(root.EndsWith(sep) ? root : root + sep, compare);
    }

    public static void RequireNoLinksBelow(string root, string full)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(full)) { throw new ConfinementDenied(ConfinementReason.Empty); }
        string rootFull = Normalize(root), target = Normalize(full);
        if (!IsInside(target, rootFull, Current)) { throw new ConfinementDenied(ConfinementReason.Outside); }
        var current = rootFull;
        foreach (var part in LexicalPathConfinement.Relative(target, rootFull, Current))
        {
            current = Path.Combine(current, part);
            if (new FileInfo(current).LinkTarget is not null) { throw new ConfinementDenied(ConfinementReason.LinkEscape); }
            if (!Exists(current)) { break; }
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) { throw new ConfinementDenied(ConfinementReason.LinkEscape); }
        }
    }

    private static string Prepare(IReadOnlyList<string> roots, string relativeOrRooted, PathFlavor flavor)
    {
        if (string.IsNullOrWhiteSpace(relativeOrRooted)) { throw new ConfinementDenied(ConfinementReason.Empty); }
        if (relativeOrRooted.Any(static ch => ch < ' ' || ch == '\u007f')) { throw new ConfinementDenied(ConfinementReason.Control); }
        if (roots.Count == 0) { throw new ConfinementDenied(ConfinementReason.Outside); }
        LexicalPathConfinement.RejectExtended(relativeOrRooted, flavor);
        if (flavor == Current)
        {
            var combined = Path.IsPathRooted(relativeOrRooted) ? relativeOrRooted : Path.Combine(roots[0], relativeOrRooted);
            try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(combined)); }
            catch (PathTooLongException) { throw new ConfinementDenied(ConfinementReason.TooLong); }
            catch (ArgumentException) { throw new ConfinementDenied(ConfinementReason.Name); }
        }
        return LexicalPathConfinement.Lexical(LexicalPathConfinement.NormRoot(roots[0], flavor), relativeOrRooted, flavor);
    }

    private static string Finish(IReadOnlyList<string> roots, string full, PathFlavor flavor, string? osStateDir, string? secretsDir, bool walkLinks)
    {
        ValidatePathRules(roots, full, flavor, osStateDir, secretsDir);
        if (!walkLinks) { return full; }
        var linked = Walk(full);
        if (!string.Equals(linked, full, LexicalPathConfinement.Comparison(flavor)))
        {
            ValidatePathRules(roots, linked, flavor, osStateDir, secretsDir);
        }
        return linked;
    }

    private static void ValidatePathRules(IReadOnlyList<string> roots, string full, PathFlavor flavor, string? osStateDir, string? secretsDir)
    {
        if (full.Length > ModelLengthLimit) { throw new ConfinementDenied(ConfinementReason.TooLong); }
        var root = Containing(roots, full, flavor);
        Deny(full, flavor, osStateDir, secretsDir);
        foreach (var part in LexicalPathConfinement.Relative(full, root, flavor)) { LexicalPathConfinement.RejectSegment(part, flavor); }
    }

    private static string Walk(string full)
    {
        var root = Path.GetPathRoot(full) ?? "";
        var parts = Rest(full, root);
        var current = root;
        for (var i = 0; i < parts.Length; i++)
        {
            var next = Path.Combine(current, parts[i]);
            if (!Exists(next))
            {
                if (IsReparsePointOrLink(next)) { throw new ConfinementDenied(ConfinementReason.LinkEscape); }
                for (var j = i; j < parts.Length; j++) { current = Path.Combine(current, parts[j]); }
                return Path.TrimEndingDirectorySeparator(current);
            }

            var target = ResolveLinkTargetSafe(next);
            current = target is null ? next : Path.TrimEndingDirectorySeparator(target);
        }

        return Path.TrimEndingDirectorySeparator(current);
    }

    private static bool IsReparsePointOrLink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget is not null
                || new DirectoryInfo(path).LinkTarget is not null
                || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return false; }
    }

    private static string? ResolveLinkTargetSafe(string path)
    {
        try { return Info(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { throw new ConfinementDenied(ConfinementReason.LinkEscape); }
    }

    private static void Deny(string full, PathFlavor flavor, string? osStateDir, string? secretsDir)
    {
        var compare = LexicalPathConfinement.DenyComparison(flavor);
        foreach (var prefix in HardDenyList.For(flavor, osStateDir, secretsDir))
        {
            var norm = flavor == Current ? LexicalPathConfinement.SafeNorm(prefix) : prefix.Replace(LexicalPathConfinement.Alt(flavor), LexicalPathConfinement.Sep(flavor));
            if (IsInside(full, LexicalPathConfinement.TrimSep(norm, flavor), flavor) || IsInside(full.Normalize(NormalizationForm.FormC), norm.Normalize(NormalizationForm.FormC), flavor))
            {
                throw new ConfinementDenied(ConfinementReason.HardDeny);
            }
        }
        foreach (var part in LexicalPathConfinement.SegmentsOf(full, flavor))
        {
            var name = flavor == PathFlavor.Windows ? part.TrimEnd(' ', '.') : part;
            foreach (var denied in HardDenyList.Segments) { if (string.Equals(name, denied, compare)) { throw new ConfinementDenied(ConfinementReason.HardDeny); } }
        }
    }

    private static string[] Rest(string full, string root)
        => full.Length <= root.Length ? [] : full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
    private static FileSystemInfo Info(string path) => Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
}
