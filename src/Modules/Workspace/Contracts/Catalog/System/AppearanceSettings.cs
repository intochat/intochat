using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Appearance mode: follow the device, or force a light or dark palette.</summary>
public enum ThemeMode { Auto, Light, Dark }

/// <summary>The seven visual identities the shell and Settings share.</summary>
public enum StylePreset { FluentAcrylic, SpatialGlass, CyberSynaptic, WarmPaper, FluentWarmMica, LinearCarbon, NordicTactical }

/// <summary>The plain desktop canvas colours.</summary>
public enum DesktopTone { Cream, Sand, Peat, Ink }

/// <summary>Where an appearance value is stored. Brain values live in <c>os.settings</c>; device values stay on this machine.</summary>
public enum AppearanceLayer { Brain, Device }

/// <summary>
/// The one typed appearance aggregate the shell applies: mode, visual identity, desktop tone, language,
/// time zone and date format. It is a projection of <see cref="UserSettingsState"/>; the legacy
/// <c>Theme</c> field is no longer a writer.
/// </summary>
public sealed record AppearanceSettings(
    ThemeMode Mode,
    StylePreset Preset,
    DesktopTone Tone,
    string Language,
    string TimeZone,
    string DateFormat,
    string Accent = "default",
    string Density = "comfortable",
    string Radius = "fluent",
    string Motion = "spring");

/// <summary>The stored variable keys the appearance aggregate reads and writes.</summary>
public static class AppearanceSettingsKeys
{
    public const string Accent = "ui.accent";
    public const string Density = "ui.density";
    public const string Radius = "ui.radius";
    public const string Motion = "ui.motion";
}

/// <summary>Reads and applies the typed appearance aggregate, one resolver for Settings and every reader.</summary>
[NeuronAlias("os.appearance"), DefaultNeuronType("os.appearance"), DefaultNeuronKey(DefaultKey)]
[Public]
public interface IAppearanceSettings
{
    const string DefaultKey = "appearance";

    static string Key(BrainId brainId) => $"{brainId.Value}/appearance";

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<AppearanceSettings> Read(CancellationToken cancellationToken = default);

    Task Apply(AppearanceSettings next, AppearanceLayer layer = AppearanceLayer.Brain, CancellationToken cancellationToken = default);
}

/// <summary>The one grammar between the stored string ids and the typed appearance aggregate.</summary>
public static class AppearanceSettingsMapping
{
    public static AppearanceSettings From(UserSettingsState settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new AppearanceSettings(
            Mode(settings.ThemeMode),
            Preset(settings.StylePreset),
            Tone(settings.DesktopTone),
            string.IsNullOrWhiteSpace(settings.Language) ? "English" : settings.Language,
            string.IsNullOrWhiteSpace(settings.TimeZone) ? "UTC" : settings.TimeZone,
            string.IsNullOrWhiteSpace(settings.DateFormat) ? "17 Oct 2026" : settings.DateFormat,
            Variable(settings.Variables, AppearanceSettingsKeys.Accent, "default"),
            Variable(settings.Variables, AppearanceSettingsKeys.Density, "comfortable"),
            Variable(settings.Variables, AppearanceSettingsKeys.Radius, "fluent"),
            Variable(settings.Variables, AppearanceSettingsKeys.Motion, "spring"));
    }

    private static string Variable(IReadOnlyList<UserVariableEntry>? variables, string key, string fallback)
        => (variables ?? []).FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase)) is { Value.Length: > 0 } value
            ? value.Value.Trim()
            : fallback;

    public static ThemeMode Mode(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        "light" => ThemeMode.Light,
        "dark" => ThemeMode.Dark,
        _ => ThemeMode.Auto,
    };

    public static StylePreset Preset(string? id) => SettingChoices.NormalizeStylePreset(id) switch
    {
        "fluent-acrylic" => StylePreset.FluentAcrylic,
        "spatial-glass" => StylePreset.SpatialGlass,
        "cyber-synaptic" => StylePreset.CyberSynaptic,
        "fluent-warm-mica" => StylePreset.FluentWarmMica,
        "linear-carbon" => StylePreset.LinearCarbon,
        "nordic-tactical" => StylePreset.NordicTactical,
        _ => StylePreset.WarmPaper,
    };

    public static DesktopTone Tone(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        "sand" => DesktopTone.Sand,
        "peat" => DesktopTone.Peat,
        "ink" => DesktopTone.Ink,
        _ => DesktopTone.Cream,
    };

    public static string Id(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => "light",
        ThemeMode.Dark => "dark",
        _ => "auto",
    };

    public static string Id(StylePreset preset) => preset switch
    {
        StylePreset.FluentAcrylic => "fluent-acrylic",
        StylePreset.SpatialGlass => "spatial-glass",
        StylePreset.CyberSynaptic => "cyber-synaptic",
        StylePreset.FluentWarmMica => "fluent-warm-mica",
        StylePreset.LinearCarbon => "linear-carbon",
        StylePreset.NordicTactical => "nordic-tactical",
        _ => "warm-paper",
    };

    public static string Id(DesktopTone tone) => tone switch
    {
        DesktopTone.Sand => "sand",
        DesktopTone.Peat => "peat",
        DesktopTone.Ink => "ink",
        _ => "cream",
    };
}
