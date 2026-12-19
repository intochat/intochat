using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;


/// <summary>The one appearance aggregate Settings reads and writes.</summary>
public sealed record GeneralAppearanceState(
    string DisplayName = "User",
    string Theme = "dark",
    string DefaultModel = "",
    string StylePreset = "warm-paper",
    string BarLayout = "floating-glass",
    string ThemeMode = "auto",
    string DesktopTone = "cream",
    string Language = "English",
    string TimeZone = "UTC",
    string DateFormat = "17 Oct 2026",
    bool ShowOsBarNotifications = true,
    bool ShowOsBarComputeMeter = true,
    bool ShowOsBarClock = true,
    string? ExportedArchiveJson = null,
    IReadOnlyList<UserVariableEntry>? Variables = null,
    InoStopStatus? InoStopped = null,
    bool CancelInoFlows = false,
    bool ConfirmingInoStop = false,
    string DatePreview = "",
    string TimePreview = "",
    string TimeZoneLabel = "UTC",
    string LanguageNote = UiFormat.LanguageNote,
    string Accent = "default",
    string Density = "comfortable",
    string Radius = "fluent",
    string Motion = "spring")
{
    public GeneralAppearanceState() : this(DefaultModel: "") { }

    public string DefaultModel { get; init; } = DefaultModel ?? string.Empty;

    [Invariant("Display name and appearance tokens remain valid."), JsonIgnore]
    public bool ValidAppearanceInvariant =>
        !string.IsNullOrWhiteSpace(DisplayName)
        && DisplayName.Length <= SettingsRules.MaxDisplayNameLength
        && SettingsRules.SupportedThemes.Contains(Theme, StringComparer.Ordinal)
        && SettingsRules.SupportedThemeModes.Contains(ThemeMode, StringComparer.Ordinal);

    public Decision<GeneralAppearanceState> ApplyPreferences(
        [Sample("Ada", "")] string? displayName = null,
        [Sample("dark", "neon-invalid")] string? theme = null,
        [Sample(nameof(KnownModels.Qwen35))] string? defaultModel = null,
        [Sample("fluent-acrylic")] string? stylePreset = null,
        [Sample("floating-glass")] string? barLayout = null,
        [Sample("auto")] string? themeMode = null,
        [Sample("cream")] string? desktopTone = null)
    {
        if (Decision.Check(
                "apply-preferences",
                SettingsRules.ValidDisplayNameRule(displayName),
                SettingsRules.ValidThemeRule(theme),
                SettingsRules.ValidStylePresetRule(stylePreset),
                SettingsRules.ValidBarLayoutRule(barLayout),
                SettingsRules.ValidThemeModeRule(themeMode),
                SettingsRules.ValidDesktopToneRule(desktopTone)) is { } rejected)
        {
            return rejected;
        }

        return Decision.Accept(this with
        {
            DisplayName = displayName is null ? DisplayName : displayName.Trim(),
            Theme = theme is null ? Theme : theme.Trim().ToLowerInvariant(),
            DefaultModel = string.IsNullOrWhiteSpace(defaultModel) ? DefaultModel : defaultModel.Trim(),
            StylePreset = stylePreset is null ? StylePreset : stylePreset.Trim().ToLowerInvariant(),
            BarLayout = barLayout is null ? BarLayout : barLayout.Trim().ToLowerInvariant(),
            ThemeMode = themeMode is null ? ThemeMode : themeMode.Trim().ToLowerInvariant(),
            DesktopTone = desktopTone is null ? DesktopTone : desktopTone.Trim().ToLowerInvariant(),
        });
    }

    [IgnoreExplore]
    public GeneralAppearanceState ApplyBarToggle(string key, bool isOn) => key switch
    {
        "bar-notifications" => this with { ShowOsBarNotifications = isOn },
        "bar-compute" => this with { ShowOsBarComputeMeter = isOn },
        "bar-clock" => this with { ShowOsBarClock = isOn },
        _ => this,
    };

    [IgnoreExplore]
    public GeneralAppearanceState HydrateFrom(UserSettingsState user, string? archiveJson = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        var trimmedName = user.DisplayName?.Trim();
        var cleanName = string.IsNullOrWhiteSpace(trimmedName)
            ? DisplayName
            : trimmedName.Length <= SettingsRules.MaxDisplayNameLength ? trimmedName : trimmedName[..SettingsRules.MaxDisplayNameLength];
        var cleanTheme = !string.IsNullOrWhiteSpace(user.Theme) && SettingsRules.SupportedThemes.Contains(user.Theme.Trim().ToLowerInvariant(), StringComparer.Ordinal)
            ? user.Theme.Trim().ToLowerInvariant()
            : Theme;
        var cleanMode = !string.IsNullOrWhiteSpace(user.ThemeMode) && SettingsRules.SupportedThemeModes.Contains(user.ThemeMode.Trim().ToLowerInvariant(), StringComparer.Ordinal)
            ? user.ThemeMode.Trim().ToLowerInvariant()
            : ThemeMode;
        var vars = (user.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        var appearance = AppearanceSettingsMapping.From(user);

        return this with
        {
            DisplayName = cleanName,
            Theme = cleanTheme,
            DefaultModel = string.IsNullOrWhiteSpace(user.DefaultModel) ? DefaultModel : user.DefaultModel.Trim(),
            StylePreset = string.IsNullOrWhiteSpace(user.StylePreset) ? StylePreset : SettingChoices.NormalizeStylePreset(user.StylePreset),
            BarLayout = string.IsNullOrWhiteSpace(user.BarLayout) ? BarLayout : SettingChoices.NormalizeBarLayout(user.BarLayout),
            ThemeMode = cleanMode,
            DesktopTone = string.IsNullOrWhiteSpace(user.DesktopTone) ? DesktopTone : user.DesktopTone,
            Language = string.IsNullOrWhiteSpace(user.Language) ? Language : user.Language,
            TimeZone = string.IsNullOrWhiteSpace(user.TimeZone) ? TimeZone : user.TimeZone,
            DateFormat = string.IsNullOrWhiteSpace(user.DateFormat) ? DateFormat : user.DateFormat,
            Accent = appearance.Accent,
            Density = appearance.Density,
            Radius = appearance.Radius,
            Motion = appearance.Motion,
            ShowOsBarNotifications = SettingsRules.ResolveStoredBool(vars, "settings.toggle.bar-notifications", ShowOsBarNotifications),
            ShowOsBarComputeMeter = SettingsRules.ResolveStoredBool(vars, "settings.toggle.bar-compute", ShowOsBarComputeMeter),
            ShowOsBarClock = SettingsRules.ResolveStoredBool(vars, "settings.toggle.bar-clock", ShowOsBarClock),
            ExportedArchiveJson = archiveJson ?? ExportedArchiveJson,
            Variables = vars,
        };
    }
}
