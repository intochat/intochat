namespace IntoChat.Sdk.Settings;

public sealed record SettingChoice(string Id, string Label);

public static class SettingChoices
{
    public static readonly SettingChoice[] ThemeModes =
    [
        new("auto", "Auto"),
        new("light", "Light"),
        new("dark", "Dark"),
    ];

    public static readonly SettingChoice[] StylePresets =
    [
        new("warm-paper", "WarmPaper (Default)"),
        new("warm-ink", "WarmInk"),
        new("nordic-slate", "Nordic Slate"),
        new("forest-moss", "Forest Moss"),
        new("terracotta", "Terracotta"),
        new("amethyst", "Amethyst"),
        new("monochrome", "Monochrome"),
    ];

    public static readonly SettingChoice[] DesktopTones =
    [
        new("cream", "Cream"),
        new("sand", "Sand"),
        new("peat", "Peat"),
        new("ink", "Ink"),
    ];

    public static readonly SettingChoice[] BarLayouts =
    [
        new("floating-glass", "Floating Glass Dock"),
        new("split-top", "Top Bar + Floating Dock"),
        new("classic-bottom", "Full-Width Bottom Bar"),
        new("compact-pill", "Compact Pill Bar"),
    ];

    public static readonly SettingChoice[] DateFormats =
    [
        new("17 Oct 2026", "17 Oct 2026"),
        new("2026-10-17", "2026-10-17"),
        new("10/17/2026", "10/17/2026"),
    ];

    public static readonly SettingChoice[] Languages =
    [
        new("English", "English"),
        new("Norsk", "Norsk"),
        new("Nederlands", "Nederlands"),
        new("Deutsch", "Deutsch"),
        new("Français", "Français"),
        new("Español", "Español"),
    ];

    public static readonly SettingChoice[] TimeZones =
    [
        new("UTC", "UTC"),
        new("Europe/Oslo", "Europe/Oslo (UTC+1)"),
        new("Europe/Amsterdam", "Europe/Amsterdam (UTC+1)"),
        new("Europe/London", "Europe/London (UTC+0)"),
        new("Europe/Berlin", "Europe/Berlin (UTC+1)"),
        new("America/New_York", "America/New_York (UTC-5)"),
        new("America/Los_Angeles", "America/Los_Angeles (UTC-8)"),
        new("Asia/Tokyo", "Asia/Tokyo (UTC+9)"),
        new("Asia/Kolkata", "Asia/Kolkata (UTC+5:30)"),
        new("Australia/Sydney", "Australia/Sydney (UTC+11)"),
    ];

    public static readonly string[] ThemeModeIds = [.. ThemeModes.Select(static c => c.Id)];
    public static readonly string[] StylePresetIds = [.. StylePresets.Select(static c => c.Id)];
    public static readonly string[] DesktopToneIds = [.. DesktopTones.Select(static c => c.Id)];
    public static readonly string[] BarLayoutIds = [.. BarLayouts.Select(static c => c.Id)];
    public static readonly string[] DateFormatIds = [.. DateFormats.Select(static c => c.Id)];

    public static string LabelOf(IReadOnlyList<SettingChoice> choices, string? id)
        => choices.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))?.Label ?? id ?? string.Empty;

    public static string NormalizeStylePreset(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        "intochat" or "paper" or "midnight" or "nordic" or "dark" or "light"
            or "fluent-acrylic" or "fluent-warm-mica" or "fluent-leather" or "spatial-glass" => "warm-paper",
        "linear" or "linear-carbon" or "obsidian-ink" => "warm-ink",
        "nordic-tactical" => "nordic-slate",
        "cyber-synaptic" => "forest-moss",
        null or "" => "warm-paper",
        var value => value,
    };

    public static string NormalizeBarLayout(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        "floating-dock" or "floating" or null or "" => "floating-glass",
        "split-top-dock" or "split-top" => "split-top",
        var value => value,
    };
}
