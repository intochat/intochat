using System.Text.Json.Serialization;

namespace IntoChat.Modules.Apps;

public sealed record AppearancePreferences(
    ThemeMode Mode,
    StylePreset Preset,
    DesktopTone Tone,
    string Accent = "default",
    string Density = "comfortable",
    string Radius = "fluent",
    string Motion = "spring")
{
    public static AppearancePreferences Default { get; } = new(
        ThemeMode.Auto,
        StylePreset.WarmPaper,
        DesktopTone.Cream);

    public static AppearancePreferences From(UserSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new AppearancePreferences(
            AppearanceSettingsMapping.Mode(state.ThemeMode),
            AppearanceSettingsMapping.Preset(state.StylePreset),
            AppearanceSettingsMapping.Tone(state.DesktopTone),
            ReadVar(state.Variables, AppearanceSettingsKeys.Accent, "default"),
            ReadVar(state.Variables, AppearanceSettingsKeys.Density, "comfortable"),
            ReadVar(state.Variables, AppearanceSettingsKeys.Radius, "fluent"),
            ReadVar(state.Variables, AppearanceSettingsKeys.Motion, "spring"));
    }

    internal static string ReadVar(IReadOnlyList<UserVariableEntry>? variables, string key, string fallback)
        => (variables ?? []).FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase)) is { Value.Length: > 0 } entry
            ? entry.Value.Trim()
            : fallback;
}

public sealed record DesktopShellPreferences(
    string BarLayout = "floating-glass",
    bool ShowNotifications = true,
    bool ShowComputeMeter = true,
    bool ShowClock = true)
{
    public const string BarNotificationsKey = "settings.toggle.bar-notifications";
    public const string BarComputeKey = "settings.toggle.bar-compute";
    public const string BarClockKey = "settings.toggle.bar-clock";

    public static DesktopShellPreferences Default { get; } = new();

    public static DesktopShellPreferences From(UserSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new DesktopShellPreferences(
            SettingChoices.NormalizeBarLayout(state.BarLayout),
            ReadBool(state.Variables, BarNotificationsKey, fallback: true),
            ReadBool(state.Variables, BarComputeKey, fallback: true),
            ReadBool(state.Variables, BarClockKey, fallback: true));
    }

    private static bool ReadBool(IReadOnlyList<UserVariableEntry>? variables, string key, bool fallback)
    {
        var raw = AppearancePreferences.ReadVar(variables, key, string.Empty);
        if (string.IsNullOrEmpty(raw)) { return fallback; }
        return raw.ToLowerInvariant() switch
        {
            "true" or "1" or "on" or "yes" => true,
            "false" or "0" or "off" or "no" => false,
            _ => fallback,
        };
    }
}

public sealed record LocalizationPreferences(
    string Language = "English",
    string TimeZone = "UTC",
    string DateFormat = "17 Oct 2026")
{
    public static LocalizationPreferences Default { get; } = new();

    public static LocalizationPreferences From(UserSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new LocalizationPreferences(
            string.IsNullOrWhiteSpace(state.Language) ? "English" : state.Language.Trim(),
            string.IsNullOrWhiteSpace(state.TimeZone) ? "UTC" : state.TimeZone.Trim(),
            string.IsNullOrWhiteSpace(state.DateFormat) ? "17 Oct 2026" : state.DateFormat.Trim());
    }
}

[Orleans.GenerateSerializer, Orleans.Alias("os.settings.appearance-patch")]
public sealed record AppearancePatch(
    [property: Orleans.Id(0)] ThemeMode? Mode = null,
    [property: Orleans.Id(1)] StylePreset? Preset = null,
    [property: Orleans.Id(2)] DesktopTone? Tone = null,
    [property: Orleans.Id(3)] string? Accent = null,
    [property: Orleans.Id(4)] string? Density = null,
    [property: Orleans.Id(5)] string? Radius = null,
    [property: Orleans.Id(6)] string? Motion = null);

[Orleans.GenerateSerializer, Orleans.Alias("os.settings.desktop-patch")]
public sealed record DesktopShellPatch(
    [property: Orleans.Id(0)] string? BarLayout = null,
    [property: Orleans.Id(1)] bool? ShowNotifications = null,
    [property: Orleans.Id(2)] bool? ShowComputeMeter = null,
    [property: Orleans.Id(3)] bool? ShowClock = null);

[Orleans.GenerateSerializer, Orleans.Alias("os.settings.locale-patch")]
public sealed record LocalizationPatch(
    [property: Orleans.Id(0)] string? Language = null,
    [property: Orleans.Id(1)] string? TimeZone = null,
    [property: Orleans.Id(2)] string? DateFormat = null);

[Orleans.GenerateSerializer, Orleans.Alias("os.settings.preferences-patch")]
public sealed record PreferencesPatch(
    [property: Orleans.Id(0)] string? DisplayName = null,
    [property: Orleans.Id(1)] string? DefaultModel = null,
    [property: Orleans.Id(2)] string? ArtCraftDefaultMode = null,
    [property: Orleans.Id(3)] AppearancePatch? Appearance = null,
    [property: Orleans.Id(4)] DesktopShellPatch? Desktop = null,
    [property: Orleans.Id(5)] LocalizationPatch? Locale = null,
    [property: Orleans.Id(6)] IReadOnlyDictionary<string, string>? Variables = null)
{
    [JsonIgnore]
    public bool IsEmpty =>
        DisplayName is null
        && DefaultModel is null
        && ArtCraftDefaultMode is null
        && Appearance is null
        && Desktop is null
        && Locale is null
        && (Variables is null || Variables.Count == 0);
}
