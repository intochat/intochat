using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Modules.Identity.Contracts.Accounts;

// The local presence file (<home>/run/presence): where every reader finds it and the one token it holds. The kernel writes
// raw secret bytes and the Desktop writes Base64Url text; both read back as the token a presence header carries.
public static class PresenceFile
{
    public const string HomeKey = "IntoChatOS:Home";

    // The explicit file setting, then <home>/run/presence, then ~/.intochat/run/presence. Configured is false only for the
    // user-profile fallback.
    public static (string? Path, bool Configured) Locate(Func<string, string?> setting, string? userProfile = null)
    {
        ArgumentNullException.ThrowIfNull(setting);
        if (Usable(setting(PresenceProof.TokenFileConfigurationKey)) is { } file)
        {
            return (file, true);
        }

        if (Usable(setting(HomeKey)) is { } home)
        {
            var trimmed = home.Trim();
            if (string.Equals(trimmed, ":amnesic:", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, ":memory:", StringComparison.OrdinalIgnoreCase))
            {
                return (null, false);
            }

            return (Under(home), true);
        }

        var profile = Usable(userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        return (profile is null ? null : Under(Path.Combine(profile, ".intochat")), false);
    }

    public static string Under(string home) => Path.Combine(home, "run", "presence");

    // Null when the file is missing (or removed while being read) or empty.
    public static string? ReadToken(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return File.ReadAllBytes(path) is { Length: > 0 } bytes ? TokenOf(bytes) : null;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    // Printable text is the token itself; other material of at least SecretByteCount bytes is the secret (Base64Url);
    // anything shorter is stretched through SHA-256 first.
    public static string TokenOf(ReadOnlySpan<byte> fileBytes)
    {
        if (IsAllPrintableAscii(fileBytes) && Encoding.UTF8.GetString(fileBytes).Trim() is { Length: > 0 } text)
        {
            return text;
        }

        return fileBytes.Length >= PresenceProof.SecretByteCount
            ? Base64Url.EncodeToString(fileBytes)
            : Base64Url.EncodeToString(SHA256.HashData(fileBytes));
    }

    private static string? Usable(string? path)
        => string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ? null : path;

    private static bool IsAllPrintableAscii(ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            if (b is not ((byte)'\r' or (byte)'\n' or (byte)'\t' or >= 0x21 and <= 0x7E))
            {
                return false;
            }
        }

        return true;
    }
}
