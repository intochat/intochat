using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Validation and normalization rules for custom specialist bot handles (e.g. <c>@reviewer</c>, <c>@sql-analyst</c>).
/// </summary>
public static partial class AppAgentHandle
{
    public const string ReservedInoHandle = "@ino";
    public const int MinSlugLength = 2;
    public const int MaxSlugLength = 32;

    [GeneratedRegex("^[a-z][a-z0-9-]{1,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex HandleSlugPattern();

    /// <summary>
    /// Normalizes a raw handle (with or without leading <c>@</c>) into canonical lowercase <c>@slug</c> form.
    /// Rejects invalid syntax and the reserved <c>@ino</c> handle.
    /// </summary>
    public static string Normalize(string? rawHandle)
        => TryNormalize(rawHandle, out var normalized, out var error)
            ? normalized
            : throw new InvalidDataException(error);

    /// <summary>
    /// Attempts to normalize a raw specialist handle, returning a user-actionable error when invalid.
    /// </summary>
    public static bool TryNormalize(string? rawHandle, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(rawHandle))
        {
            error = "Specialist handle must be non-empty (for example '@reviewer' or '@sql-analyst').";
            return false;
        }

        var trimmed = rawHandle.Trim();
        var slug = (trimmed.StartsWith('@') ? trimmed[1..] : trimmed).ToLowerInvariant();

        if (slug.Length is < MinSlugLength or > MaxSlugLength
            || slug.EndsWith('-')
            || slug.Contains("--", StringComparison.Ordinal)
            || !HandleSlugPattern().IsMatch(slug))
        {
            error = $"Specialist handle '{trimmed}' is invalid. Use '@name' with 2-32 lowercase letters, digits, or single hyphens (starting with a letter, not ending with '-').";
            return false;
        }

        var candidate = "@" + slug;
        if (string.Equals(candidate, ReservedInoHandle, StringComparison.Ordinal))
        {
            error = "Handle '@ino' is reserved for Ino and cannot be assigned to a custom specialist.";
            return false;
        }

        normalized = candidate;
        return true;
    }
}
