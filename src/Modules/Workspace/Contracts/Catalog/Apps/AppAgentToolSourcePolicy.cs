using System.Text.RegularExpressions;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Format and same-brain confinement rules for specialist <see cref="AppAgent.ToolSources"/> connection keys
/// (<c>{brain}/connection/{connector}/{name}</c>).
/// </summary>
public static partial class AppAgentToolSourcePolicy
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeSegmentPattern();

    /// <summary>
    /// Validates that <paramref name="rawKey"/> is a canonical, traversal-free connection key
    /// (<c>{brain}/connection/{connector}/{name}</c>) and returns the trimmed key and owning brain id.
    /// </summary>
    public static (string Key, string BrainId) ValidateKeyFormat(string? rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey) || rawKey.Length > 512 || rawKey.Any(char.IsControl))
        {
            throw new InvalidDataException("Every agent tool source must be a non-empty connection key of the form '{brain}/connection/{connector}/{name}'.");
        }

        var trimmed = rawKey.Trim();
        var unescaped = Uri.UnescapeDataString(trimmed);
        if (trimmed.Contains('\\', StringComparison.Ordinal)
            || unescaped.Contains('\\', StringComparison.Ordinal)
            || !string.Equals(trimmed, unescaped, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Agent tool source '{trimmed}' contains invalid or escaped path characters.");
        }

        var parts = trimmed.Split('/', StringSplitOptions.None);
        if (parts.Length != 4
            || !string.Equals(parts[1], "connection", StringComparison.Ordinal)
            || !SafeSegmentPattern().IsMatch(parts[0])
            || !SafeSegmentPattern().IsMatch(parts[2])
            || !SafeSegmentPattern().IsMatch(parts[3]))
        {
            throw new InvalidDataException(
                $"Agent tool source '{trimmed}' must match canonical connection key format '{{brain}}/connection/{{connector}}/{{name}}'.");
        }

        return (trimmed, parts[0]);
    }

    /// <summary>
    /// Validates format and enforces same-brain ownership fail-closed: throws <see cref="UnauthorizedAccessException"/>
    /// whenever <paramref name="rawKey"/> belongs to another brain.
    /// </summary>
    public static string ValidateSameBrain(string? rawKey, string expectedBrainId)
    {
        if (string.IsNullOrWhiteSpace(expectedBrainId))
        {
            throw new UnauthorizedAccessException("Cannot validate tool source ownership without an active brain id.");
        }

        var (key, sourceBrain) = ValidateKeyFormat(rawKey);
        if (!string.Equals(sourceBrain, expectedBrainId.Trim(), StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(
                $"Tool source '{key}' belongs to brain '{sourceBrain}' and cannot be accessed from brain '{expectedBrainId.Trim()}'.");
        }

        return key;
    }
}
