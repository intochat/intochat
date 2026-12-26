using Orleans.Concurrency;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.Settings;

public enum ThemeMode { Auto, Light, Dark }

public enum StylePreset { FluentAcrylic, SpatialGlass, CyberSynaptic, WarmPaper, FluentWarmMica, LinearCarbon, NordicTactical }

public enum DesktopTone { Cream, Sand, Peat, Ink }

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

public static class AppearanceSettingsKeys
{
    public const string Accent = "ui.accent";
    public const string Density = "ui.density";
    public const string Radius = "ui.radius";
    public const string Motion = "ui.motion";
}

[NeuronAlias("os.appearance"), DefaultNeuronType("os.appearance"), DefaultNeuronKey(DefaultKey)]
[Public]
public interface IAppearanceSettings
{
    const string DefaultKey = "appearance";

    static string Key(BrainId brainId) => $"{brainId.Value}/appearance";

    [ReadOnly]
    Task<AppearanceSettings> Read(CancellationToken cancellationToken = default);

    Task Apply(AppearanceSettings next, CancellationToken cancellationToken = default);
}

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
