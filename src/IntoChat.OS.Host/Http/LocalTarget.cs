namespace IntoChat.OS.Host.Http;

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
