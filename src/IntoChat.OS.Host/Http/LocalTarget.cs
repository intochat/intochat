namespace IntoChat.OS.Host.Http;

// A path a sign-in step may redirect to on the same host: rooted, not protocol-relative ("//", "/\"), no control characters.
public static class LocalTarget
{
    public static bool IsSafe(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target[0] != '/') { return false; }
        if (target.Length > 1 && target[1] is '/' or '\\') { return false; }
        foreach (var c in target)
        {
            if (c < 0x20 || c == 0x7F) { return false; }
        }
        return true;
    }
}
