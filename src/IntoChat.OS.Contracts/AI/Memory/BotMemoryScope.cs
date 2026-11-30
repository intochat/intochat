using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.Apps;

// Lives in the AI context (memory scopes name it) under its original namespace and assembly (#642).
/// <summary>
/// Strict path confinement and cross-bot isolation rules for <see cref="MemoryScope.IsolatedBotScope"/>
/// rooted at <c>memory/bots/{appId}</c>.
/// </summary>
public static partial class BotMemoryScope
{
    public const string RootPrefix = "memory/bots/";

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeAppIdPattern();

    /// <summary>Normalizes and validates an app ID segment for <c>memory/bots/{appId}</c>.</summary>
    public static string NormalizeAppId(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            throw new ArgumentException("Specialist app id is required for IsolatedBotScope.", nameof(appId));
        }

        var trimmed = appId.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal)
            || trimmed.Contains('\\', StringComparison.Ordinal)
            || trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.Contains('\0', StringComparison.Ordinal)
            || trimmed.Any(char.IsControl))
        {
            throw new ArgumentException($"Specialist app id '{appId}' contains disallowed path characters.", nameof(appId));
        }

        var normalized = trimmed.ToLowerInvariant();
        if (!SafeAppIdPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Specialist app id '{appId}' must contain only lowercase letters, digits, '-' or '_'.", nameof(appId));
        }

        return normalized;
    }

    /// <summary>Returns the canonical isolated memory root key <c>memory/bots/{appId}</c>.</summary>
    public static string RootFor(string appId) => RootPrefix + NormalizeAppId(appId);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex SegmentPattern();

    /// <summary>
    /// Confines a relative memory path strictly inside <c>memory/bots/{appId}</c>.
    /// Rejects path traversal, cross-bot paths, absolute paths, and host secret/identity paths.
    /// </summary>
    public static string ResolveConfinedPath(string appId, string relativePath)
    {
        var root = RootFor(appId);
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new UnauthorizedAccessException("Memory path must be non-empty.");
        }

        if (relativePath.Contains('\0', StringComparison.Ordinal) || relativePath.Any(char.IsControl))
        {
            throw new UnauthorizedAccessException("Memory path contains control characters.");
        }

        var trimmed = relativePath.Trim();
        var unescaped = Uri.UnescapeDataString(trimmed);
        if (trimmed.Contains('\\', StringComparison.Ordinal)
            || unescaped.Contains('\\', StringComparison.Ordinal)
            || trimmed.StartsWith('/')
            || unescaped.StartsWith('/')
            || trimmed.StartsWith('~')
            || unescaped.StartsWith('~')
            || trimmed.Contains(':', StringComparison.Ordinal)
            || unescaped.Contains(':', StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Path '{relativePath}' escapes isolated bot memory root '{root}'.");
        }

        var rawSegments = trimmed.Split('/', StringSplitOptions.None);
        var unescapedSegments = unescaped.Split('/', StringSplitOptions.None);
        if (rawSegments.Length != unescapedSegments.Length)
        {
            throw new UnauthorizedAccessException($"Path '{relativePath}' escapes isolated bot memory root '{root}'.");
        }

        for (var i = 0; i < rawSegments.Length; i++)
        {
            if (!SegmentPattern().IsMatch(rawSegments[i]) || !SegmentPattern().IsMatch(unescapedSegments[i]))
            {
                throw new UnauthorizedAccessException($"Path '{relativePath}' contains invalid or traversal segments and cannot leave '{root}'.");
            }
        }

        var combined = root + "/" + string.Join('/', rawSegments);
        if (!combined.StartsWith(root + "/", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Path '{relativePath}' is outside isolated bot memory root '{root}'.");
        }

        return combined;
    }

    /// <summary>
    /// Returns <see langword="true"/> only when <paramref name="targetMemoryKey"/> belongs strictly to
    /// <paramref name="callerAppId"/>'s isolated root <c>memory/bots/{callerAppId}</c>.
    /// </summary>
    public static bool CanAccess(string callerAppId, string? targetMemoryKey)
    {
        if (string.IsNullOrWhiteSpace(targetMemoryKey))
        {
            return false;
        }

        string root;
        try
        {
            root = RootFor(callerAppId);
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (string.Equals(targetMemoryKey, root, StringComparison.Ordinal))
        {
            return true;
        }

        if (!targetMemoryKey.StartsWith(root + "/", StringComparison.Ordinal))
        {
            return false;
        }

        var tail = targetMemoryKey[(root.Length + 1)..];
        try
        {
            var confined = ResolveConfinedPath(callerAppId, tail);
            return string.Equals(confined, targetMemoryKey, StringComparison.Ordinal);
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
