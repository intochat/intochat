using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Panes;

[GenerateSerializer, Alias("settings.appearance-state")]
internal sealed record AppearanceScreenState(
    [property: Id(0)] string ThemeMode = "auto",
    [property: Id(1)] string StylePreset = "warm-paper",
    [property: Id(2)] string Density = "comfortable",
    [property: Id(3)] bool ReducedMotion = false,
    [property: Id(4)] string? Status = null,
    [property: Id(5)] bool StatusIsError = false)
{
    public AppearanceScreenState() : this("auto", "warm-paper", "comfortable", false, null, false) { }
}

[Signal("settings.appearance.set-theme")]
public sealed record SetThemeModeSignal(string Value = "auto") : Signal;

[Signal("settings.appearance.set-preset")]
public sealed record SetStylePresetSignal(string Value = "warm-paper") : Signal;

[Signal("settings.appearance.set-density")]
public sealed record SetDensitySignal(string Value = "comfortable") : Signal;

[Signal("settings.appearance.toggle-motion")]
public sealed record ToggleReducedMotionSignal(bool Reduced) : Signal;

[GrainType("settings.appearance")]
internal sealed class AppearanceScreen(
    [PersistentState("settings-appearance", "brain-state")] IPersistentState<AppearanceScreenState> state)
    : Screen<AppearanceScreenState>(state), IAppearanceScreen
{
    private static readonly ComboBoxOption[] ThemeModes =
    [
        new("auto", "Follow System Light / Dark"),
        new("light", "WarmPaper Light"),
        new("dark", "WarmInk Dark"),
    ];

    private static readonly ComboBoxOption[] Presets =
        [.. SettingChoices.StylePresets.Select(static c => new ComboBoxOption(c.Id, c.Label))];

    private static readonly ComboBoxOption[] Densities =
    [
        new("comfortable", "Comfortable"),
        new("compact", "Compact"),
        new("spacious", "Spacious"),
    ];

    protected override View Render(AppearanceScreenState s) => new("Appearance",
        Layout.VStack(
            Space.Lg,
            new Heading("Appearance", 2, "WarmPaper Light/Dark & 7 theme presets."),
            new SettingSection(
                Key: "panel:theme",
                Eyebrow: "Visual Identity",
                Children:
                [
                    new SettingRow(
                        Key: "row:style-preset",
                        Title: "WarmPaper Editorial Theme",
                        Description: "Default low-glare warm surface palette with crisp hairline dividers.",
                        Control: new Select("select:style-preset", "Palette", s.StylePreset, Presets, Sends(new SetStylePresetSignal()))),
                    new SettingRow(
                        Key: "row:theme-mode",
                        Title: "Follow System Light / Dark Mode",
                        Description: "Switches automatically between WarmPaper Light and WarmPaper Dark.",
                        Control: new Select("select:theme-mode", "Theme Mode", s.ThemeMode, ThemeModes, Sends(new SetThemeModeSignal()))),
                    new SettingRow(
                        Key: "row:density",
                        Title: "Surface Density",
                        Description: "Adjust spacing across Settings, Chat, and Studio surfaces.",
                        Control: new Select("select:density", "Density", s.Density, Densities, Sends(new SetDensitySignal()))),
                    new SettingRow(
                        Key: "row:reduced-motion",
                        Title: "Reduce Motion",
                        Description: "Minimizes spring transitions and freezes idle mascot animations.",
                        Control: new Toggle("toggle:reduced-motion", "Reduce motion", s.ReducedMotion, Sends(new ToggleReducedMotionSignal(!s.ReducedMotion)))),
                ]),
            s.Status is { Length: > 0 } status ? new StatusPill(s.StatusIsError ? StatusKind.Error : StatusKind.Done, status) : null));

    [On]
    public async Task On(SetThemeModeSignal msg)
    {
        var mode = msg.Value.Trim().ToLowerInvariant() is "light" or "dark" ? msg.Value.Trim().ToLowerInvariant() : "auto";
        var enumMode = mode switch { "light" => ThemeMode.Light, "dark" => ThemeMode.Dark, _ => ThemeMode.Auto };
        var error = await TryPatchAsync(new PreferencesPatch(Appearance: new AppearancePatch(Mode: enumMode)));
        if (error is not null)
        {
            await Show(State with { Status = error, StatusIsError = true });
            return;
        }

        await Show(State with { ThemeMode = mode, Status = $"Theme mode set to {mode}.", StatusIsError = false });
    }

    [On]
    public async Task On(SetStylePresetSignal msg)
    {
        var preset = string.IsNullOrWhiteSpace(msg.Value) ? "warm-paper" : msg.Value.Trim().ToLowerInvariant();
        if (!Enum.TryParse<StylePreset>(preset.Replace("-", "", StringComparison.Ordinal), ignoreCase: true, out var enumPreset))
        {
            await Show(State with { Status = $"Unknown style preset '{preset}'.", StatusIsError = true });
            return;
        }

        var error = await TryPatchAsync(new PreferencesPatch(Appearance: new AppearancePatch(Preset: enumPreset)));
        if (error is not null)
        {
            await Show(State with { Status = error, StatusIsError = true });
            return;
        }

        await Show(State with { StylePreset = preset, Status = $"Palette set to {preset}.", StatusIsError = false });
    }

    [On]
    public async Task On(SetDensitySignal msg)
    {
        var raw = msg.Value.Trim().ToLowerInvariant();
        var density = raw is "compact" or "spacious" ? raw : "comfortable";
        var error = await TryPatchAsync(new PreferencesPatch(Appearance: new AppearancePatch(Density: density)));
        if (error is not null)
        {
            await Show(State with { Status = error, StatusIsError = true });
            return;
        }

        await Show(State with { Density = density, Status = $"Density set to {density}.", StatusIsError = false });
    }

    [On]
    public async Task On(ToggleReducedMotionSignal msg)
    {
        var error = await TryPatchAsync(new PreferencesPatch(Appearance: new AppearancePatch(Motion: msg.Reduced ? "reduced" : "standard")));
        if (error is not null)
        {
            await Show(State with { Status = error, StatusIsError = true });
            return;
        }

        await Show(State with { ReducedMotion = msg.Reduced, Status = msg.Reduced ? "Reduced motion enabled." : "Standard desktop motion enabled.", StatusIsError = false });
    }

    private async Task<string?> TryPatchAsync(PreferencesPatch patch)
    {
        if (!IsAttached) { return null; }
        try
        {
            await ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey)).Patch(patch);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return string.IsNullOrWhiteSpace(ex.Message)
                ? "Failed to save appearance preference."
                : $"Failed to save appearance preference: {ex.Message}";
        }
    }
}
