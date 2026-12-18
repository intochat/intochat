namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Enforces the Plane 2 vs. Plane 4 boundary on <see cref="UserSettingsNeuron"/>:
/// authority, consent, custody, and secret keys may never be stored in <c>os.settings</c> variables.
/// </summary>
public static class UserSettingsKeyPolicy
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
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var trimmed = key.Trim();
        foreach (var prefix in ReservedPrefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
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
