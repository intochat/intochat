namespace IntoChat.OS.Host.Boot;

public enum SovereignBootMode
{
    DesktopHost = 0,
    Ephemeral = 1,
    Portable = 2,
    Installed = 3,
    Installer = 4,
}

public static class SovereignBootModes
{
    public static bool TryParse(ReadOnlySpan<char> value, out SovereignBootMode mode)
    {
        var trimmed = value.Trim();
        if (trimmed.Equals("desktop", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("desktop-host", StringComparison.OrdinalIgnoreCase))
        {
            mode = SovereignBootMode.DesktopHost;
            return true;
        }

        if (trimmed.Equals("ephemeral", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("amnesic", StringComparison.OrdinalIgnoreCase))
        {
            mode = SovereignBootMode.Ephemeral;
            return true;
        }

        return TryParseSingleToken(trimmed, out mode);
    }

    private static bool TryParseSingleToken(ReadOnlySpan<char> trimmed, out SovereignBootMode mode)
    {
        if (trimmed.Equals("portable", StringComparison.OrdinalIgnoreCase)) { mode = SovereignBootMode.Portable; return true; }
        if (trimmed.Equals("installed", StringComparison.OrdinalIgnoreCase)) { mode = SovereignBootMode.Installed; return true; }
        if (trimmed.Equals("installer", StringComparison.OrdinalIgnoreCase)) { mode = SovereignBootMode.Installer; return true; }
        mode = default;
        return false;
    }

    public static string ToToken(this SovereignBootMode mode) => mode switch
    {
        SovereignBootMode.DesktopHost => "desktop",
        SovereignBootMode.Ephemeral => "ephemeral",
        SovereignBootMode.Portable => "portable",
        SovereignBootMode.Installed => "installed",
        SovereignBootMode.Installer => "installer",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };
}
