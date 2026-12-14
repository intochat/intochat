using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Typed appearance sub-document projected from <see cref="UserSettingsState"/>.</summary>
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

/// <summary>Typed desktop shell sub-document projected from <see cref="UserSettingsState"/>.</summary>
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

/// <summary>Typed localization sub-document projected from <see cref="UserSettingsState"/>.</summary>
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

/// <summary>Partial atomic patch for visual appearance preferences.</summary>
public sealed record AppearancePatch(
    ThemeMode? Mode = null,
    StylePreset? Preset = null,
    DesktopTone? Tone = null,
    string? Accent = null,
    string? Density = null,
    string? Radius = null,
    string? Motion = null);

/// <summary>Partial atomic patch for desktop shell / bar preferences.</summary>
public sealed record DesktopShellPatch(
    string? BarLayout = null,
    bool? ShowNotifications = null,
    bool? ShowComputeMeter = null,
    bool? ShowClock = null);

/// <summary>Partial atomic patch for localization preferences.</summary>
public sealed record LocalizationPatch(
    string? Language = null,
    string? TimeZone = null,
    string? DateFormat = null);

/// <summary>
/// Single atomic patch command for <see cref="IUserSettings.Patch"/>.
/// Replaces multi-call sequences (SetProfile + SetUiIdentity + SetPreferences + SetVariable)
/// with one atomic grain state save and one <see cref="UserSettingsChanged"/> signal.
/// </summary>
public sealed record PreferencesPatch(
    string? DisplayName = null,
    string? DefaultModel = null,
    string? ArtCraftDefaultMode = null,
    AppearancePatch? Appearance = null,
    DesktopShellPatch? Desktop = null,
    LocalizationPatch? Locale = null,
    IReadOnlyDictionary<string, string>? Variables = null)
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
