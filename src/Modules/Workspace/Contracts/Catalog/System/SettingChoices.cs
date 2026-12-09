namespace IntoChat.OS.Modules.Apps;

/// <summary>One id and its display label for a choice control.</summary>
public sealed record SettingChoice(string Id, string Label);

/// <summary>
/// The one vocabulary for choice settings that C#, the Flutter shell and Settings all share.
/// Ids are wire values; labels are for people. Add a choice here before using it anywhere else.
/// </summary>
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
        new("fluent-acrylic", "Fluent Acrylic"),
        new("spatial-glass", "Spatial Glass"),
        new("cyber-synaptic", "Cyber Synaptic"),
        new("warm-paper", "Warm Ink & Paper"),
        new("fluent-warm-mica", "Fluent Warm Mica"),
        new("linear-carbon", "Linear Carbon"),
        new("nordic-tactical", "Nordic Tactical"),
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

    /// <summary>Maps stored ids from earlier releases to the one renderable id.</summary>
    public static string NormalizeStylePreset(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        "intochat" or "paper" or "midnight" or "nordic" or "dark" or "light" => "warm-paper",
        "fluent-leather" or "fluent-warm-mica" => "fluent-warm-mica",
        "linear" or "linear-carbon" => "linear-carbon",
        "nordic-tactical" => "nordic-tactical",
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
