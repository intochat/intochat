using System.Text.RegularExpressions;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;

namespace IntoChat.Sdk.Sandbox.Apps;

public static partial class AppAgentHandle
{
    public const string ReservedInoHandle = "@ino";
    public const int MinSlugLength = 2;
    public const int MaxSlugLength = 32;

    [GeneratedRegex("^[a-z][a-z0-9-]{1,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex HandleSlugPattern();

    public static string Normalize(string? rawHandle)
        => TryNormalize(rawHandle, out var normalized, out var error)
            ? normalized
            : throw new InvalidDataException(error);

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
        if (slug.Length is < MinSlugLength or > MaxSlugLength || slug.EndsWith('-')
            || slug.Contains("--", StringComparison.Ordinal) || !HandleSlugPattern().IsMatch(slug))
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
