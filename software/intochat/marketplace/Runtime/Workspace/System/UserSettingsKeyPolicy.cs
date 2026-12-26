namespace IntoChat.Software.Marketplace.Runtime.Workspace.System;

internal static class UserSettingsKeyPolicy
{
    public static readonly string[] ReservedPrefixes =
    [
        "settings.consent.",
        "authority.",
        "custody.",
        "secret.",
    ];

    public static bool IsReserved(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) { return false; }
        var trimmed = key.Trim();
        foreach (var prefix in ReservedPrefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { return true; }
        }
        return false;
    }

    public static string EnsureAllowed(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var trimmed = key.Trim();
        if (IsReserved(trimmed))
        {
            throw new UnauthorizedAccessException(
                $"Settings key '{trimmed}' uses a reserved authority/custody prefix and cannot be written to os.settings.");
        }
        return trimmed;
    }
}