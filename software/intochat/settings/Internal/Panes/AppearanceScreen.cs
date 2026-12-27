using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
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
    [property: Id(4)] string? Status = null)
{
    public AppearanceScreenState() : this("auto", "warm-paper", "comfortable", false, null) { }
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
        new("dark", "ObsidianInk Dark"),
    ];

    private static readonly ComboBoxOption[] Presets =
    [
        new("warm-paper", "WarmPaper Editorial (Default)"),
        new("fluent-acrylic", "Fluent Acrylic"),
        new("fluent-warm-mica", "Fluent Warm Mica"),
        new("spatial-glass", "Spatial Glass"),
        new("linear-carbon", "Linear Carbon"),
        new("cyber-synaptic", "Cyber Synaptic"),
        new("nordic-tactical", "Nordic Tactical"),
    ];

    private static readonly ComboBoxOption[] Densities =
    [
        new("comfortable", "Comfortable"),
        new("compact", "Compact"),
        new("spacious", "Spacious"),
    ];

    protected override View Render(AppearanceScreenState s) => new("Appearance",
        Ui.VStack(
            Space.Lg,
            Ui.Heading("Appearance", 2, "WarmPaper Light/Dark & 7 theme presets."),
            Ui.Panel(
                key: "panel:theme",
                title: "Visual Identity",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:style-preset",
                        title: "WarmPaper Editorial Theme",
                        description: "Default low-glare warm surface palette with crisp hairline dividers.",
                        control: Ui.Select("select:style-preset", "Palette", s.StylePreset, Presets, new SetStylePresetSignal())),
                    Ui.SettingRow(
                        key: "row:theme-mode",
                        title: "Follow System Light / Dark Mode",
                        description: "Switches automatically between WarmPaper Light and WarmPaper Dark.",
                        control: Ui.Select("select:theme-mode", "Theme Mode", s.ThemeMode, ThemeModes, new SetThemeModeSignal())),
                    Ui.SettingRow(
                        key: "row:density",
                        title: "Surface Density",
                        description: "Adjust spacing across Settings, Chat, and Studio surfaces.",
                        control: Ui.Select("select:density", "Density", s.Density, Densities, new SetDensitySignal())),
                    Ui.SettingRow(
                        key: "row:reduced-motion",
                        title: "Reduce Motion",
                        description: "Minimizes spring transitions and freezes idle mascot animations.",
                        control: Ui.Toggle("toggle:reduced-motion", "Reduce motion", s.ReducedMotion, new ToggleReducedMotionSignal(!s.ReducedMotion))))),
            s.Status is { Length: > 0 } status ? Ui.StatusPill(StatusKind.Done, status) : null));

    [On]
    public async Task On(SetThemeModeSignal msg)
    {
        var mode = msg.Value.Trim().ToLowerInvariant() is "light" or "dark" ? msg.Value.Trim().ToLowerInvariant() : "auto";
        var enumMode = mode switch { "light" => ThemeMode.Light, "dark" => ThemeMode.Dark, _ => ThemeMode.Auto };
        await TryPatchAsync(new PreferencesPatch(Appearance: new AppearancePatch(Mode: enumMode)));
        await Show(State with { ThemeMode = mode, Status = $"Theme mode set to {mode}." });
    }

    [On]
    public async Task On(SetStylePresetSignal msg)
    {
        var preset = string.IsNullOrWhiteSpace(msg.Value) ? "warm-paper" : msg.Value.Trim().ToLowerInvariant();
        if (Enum.TryParse<StylePreset>(preset.Replace("-", "", StringComparison.Ordinal), ignoreCase: true, out var enumPreset))
        {
            await TryPatchAsync(new PreferencesPatch(Appearance: new AppearancePatch(Preset: enumPreset)));
        }
        await Show(State with { StylePreset = preset, Status = $"Palette set to {preset}." });
    }

    [On]
    public async Task On(SetDensitySignal msg)
    {
        var density = msg.Value.Trim().ToLowerInvariant() == "compact" ? "compact" : "comfortable";
        await TryPatchAsync(new PreferencesPatch(Appearance: new AppearancePatch(Density: density)));
        await Show(State with { Density = density, Status = $"Density set to {density}." });
    }

    [On]
    public async Task On(ToggleReducedMotionSignal msg)
    {
        await TryPatchAsync(new PreferencesPatch(Appearance: new AppearancePatch(Motion: msg.Reduced ? "reduced" : "standard")));
        await Show(State with { ReducedMotion = msg.Reduced, Status = msg.Reduced ? "Reduced motion enabled." : "Standard desktop motion enabled." });
    }

    private async Task TryPatchAsync(PreferencesPatch patch)
    {
        if (!IsAttached) { return; }
        try { await ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey)).Patch(patch); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }
}
