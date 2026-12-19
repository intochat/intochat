using IntoChat.OS.Host.Primitives;

namespace IntoChat.OS.Modules.Apps;

internal static class SharePath
{
    public const string Mount = "work";

    public static string Normalize(string? sharePath)
    {
        var segments = Segments(sharePath, nameof(sharePath), allowAbsolute: true);
        if (segments.Length < 2 || !string.Equals(segments[0], Mount, StringComparison.Ordinal))
        {
            throw new ArgumentException($"A share names a folder or file under /{Mount}.", nameof(sharePath));
        }
        return "/" + string.Join('/', segments);
    }

    public static string Resolve(string sharePath, bool isFolder, string? relativePath)
    {
        var root = Normalize(sharePath);
        if (string.IsNullOrWhiteSpace(relativePath)) { return root; }
        if (!isFolder) { throw new ArgumentException("A shared file has no paths beneath it.", nameof(relativePath)); }
        return root + "/" + string.Join('/', Segments(relativePath, nameof(relativePath), allowAbsolute: false));
    }

    public static bool IsInside(string sharePath, string path)
    {
        ArgumentNullException.ThrowIfNull(sharePath);
        ArgumentNullException.ThrowIfNull(path);
        var share = sharePath.Split('/');
        var candidate = path.Split('/');
        return candidate.Length >= share.Length && share.AsSpan().SequenceEqual(candidate.AsSpan(0, share.Length));
    }

    private static string[] Segments(string? raw, string parameter, bool allowAbsolute)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains('\0', StringComparison.Ordinal) || raw.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException("The path is empty or holds a character a share path may not.", parameter);
        }

        var normalized = raw.Trim().Replace('\\', '/');
        if (normalized.StartsWith('/'))
        {
            if (!allowAbsolute) { throw new ArgumentException("A path under a share is relative to it.", parameter); }
            normalized = normalized[1..];
        }
        if (normalized.EndsWith('/')) { normalized = normalized[..^1]; }

        if (!SafeRelativePath.TryParse(normalized, out var safe) || !string.Equals(safe.Value, normalized, StringComparison.Ordinal))
        {
            throw new ArgumentException("The path holds a segment a share path may not.", parameter);
        }
        return safe.Value.Split('/');
    }
}
