namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal static class SkillSigningAndWeightCodec
{
    public static string NormalizeSkillId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
        {
            return string.Empty;
        }

        var trimmed = rawId.Trim().Replace('\\', '/').Trim('/');
        if (!trimmed.Contains('/', StringComparison.Ordinal))
        {
            return $"intochat/{trimmed.ToLowerInvariant()}";
        }

        var parts = trimmed.Split('/', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2
            ? $"{parts[0].ToLowerInvariant()}/{parts[1].ToLowerInvariant()}"
            : $"intochat/{trimmed.ToLowerInvariant()}";
    }
}
