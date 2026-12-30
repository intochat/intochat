namespace IntoChat.Software.Settings.Internal;

internal static class SettingsCapabilities
{
    public static bool LaunchOnStartup { get; } = false;
    public static bool VoiceVadSensitivity { get; } = false;
    public static bool ResetBrainCache { get; } = false;
    public static bool DeleteWorkspace { get; } = false;
    public static bool OpenPgAdmin { get; } = false;
    public static bool ImportSqliteToDataStudio { get; } = false;

    private static readonly HashSet<string> SupportedToggleFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "files.lease-downloads",
        "voice.caramel2-mlx",
    };

    public static bool IsToggleFlagSupported(string? flag)
        => !string.IsNullOrWhiteSpace(flag) && SupportedToggleFlags.Contains(flag.Trim());
}
