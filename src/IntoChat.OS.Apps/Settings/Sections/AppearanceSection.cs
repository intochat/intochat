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

/// <summary>General and Desktop &amp; Dock: every appearance value has one page and one aggregate.</summary>
internal sealed class AppearanceSection : ISettingsSection
{
    private static readonly (string Id, string Label)[] AccentChoices =
    [
        ("default", "Default"),
        ("cobalt", "Cobalt"),
        ("fluent-blue", "Fluent Blue"),
        ("terracotta", "Terracotta"),
        ("emerald", "Emerald"),
        ("teal", "Teal"),
        ("amber", "Amber"),
        ("crimson", "Crimson"),
        ("sage", "Sage"),
    ];

    private static readonly (string Id, string Label)[] DensityChoices =
    [
        ("compact", "Compact"),
        ("comfortable", "Comfortable"),
        ("spacious", "Spacious"),
    ];

    private static readonly (string Id, string Label)[] RadiusChoices =
    [
        ("sharp", "Sharp"),
        ("fluent", "Fluent"),
        ("pill", "Pill"),
    ];

    private static readonly (string Id, string Label)[] MotionChoices =
    [
        ("snappy", "Snappy"),
        ("spring", "Spring"),
        ("reduced", "Reduced"),
    ];

    public IReadOnlyList<string> Pages => ["general", "desktop"];

    public Node Render(string pageId, SettingsContext context) => pageId switch
    {
        "desktop" => SettingsPageRenderer.Render(DesktopPage(context), context),
        _ => SettingsPageRenderer.Render(GeneralPage(context), context),
    };

    private static SettingsPageModel GeneralPage(SettingsContext context)
    {
        var state = context.General;
        var hasNameError = context.App.LastRejection?.Operation == "apply-preferences"
            && context.App.LastRejection.Rules.Any(r => r.Contains("display_name", StringComparison.OrdinalIgnoreCase));
        var nameSaved = !hasNameError
            && (context.App.Status ?? string.Empty).StartsWith($"Saved: {state.DisplayName}", StringComparison.Ordinal);
        var displayNameField = InlineSaveField("Display name", "Your name in this workspace", state: hasNameError ? "invalid" : nameSaved ? "saved" : "idle", saveLabel: "Save")
            .Key("general:display-name-input")
            .NoLabel()
            .Value(state.DisplayName)
            .AutomationName("Display name")
            .Sends(new SettingsInlineSave("display-name"));
        if (hasNameError && context.App.LastRejection is { Messages.Length: > 0 })
        {
            displayNameField = displayNameField.Error(string.Join(" ", context.App.LastRejection.Messages));
        }

        return new SettingsPageModel(
            "general",
            "General",
            "How IntoChat looks, reads and writes dates.",
            [
                new SettingsGroupModel("preferences", string.Empty,
                [
                    new SettingsRowModel("general:display-name", "Display name",
                        "Shown on your profile, messages and shared rooms.",
                        Below: _ => displayNameField.ToNode()),
                    new SettingsRowModel("general:theme-mode", "Appearance",
                        "Light, dark, or follow your computer.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.ThemeMode, "Appearance mode", state.ThemeMode,
                            [.. SettingChoices.ThemeModes.Select(static c => new ComboBoxOption(c.Id, c.Label))]),
                        Below: _ => HStack(Space.Sm)[
                            PrefButton(state, "mode-auto", "Auto", state.ThemeMode == "auto", themeMode: "auto"),
                            PrefButton(state, "mode-light", "Light", state.ThemeMode == "light", themeMode: "light"),
                            PrefButton(state, "mode-dark", "Dark", state.ThemeMode == "dark", themeMode: "dark")
                        ]),
                    new SettingsRowModel("general:density", "Density",
                        "Scale row heights (28 / 32 / 36 px), controls and surface padding across the OS.",
                        Below: _ => Pills("general-density", DensityChoices, state.Density, "density")),
                    new SettingsRowModel("general:preview", "Today",
                        $"Dates, times and the clock use {state.TimeZoneLabel}.",
                        Control: _ => MutedText($"{state.DatePreview}  {state.TimePreview}  ·  {state.Language}").Tabular().ToNode()),
                    new SettingsRowModel("general:language", "Language", state.LanguageNote,
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.Language, "Language", state.Language,
                            ComboOptions(SettingChoices.Languages, state.Language))),
                    new SettingsRowModel("general:time-zone", "Time zone", "Used for dates, schedules and usage reports.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.TimeZoneChoice, "Time zone", state.TimeZone,
                            ComboOptions(SettingChoices.TimeZones, state.TimeZone))),
                    new SettingsRowModel("general:date-format", "Date format", "How dates appear in sessions, tables and exports.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.DateFormatChoice, "Date format", state.DateFormat,
                            ComboOptions(SettingChoices.DateFormats, state.DateFormat))),
                ]),
            ]);
    }

    private static SettingsPageModel DesktopPage(SettingsContext context)
    {
        var state = context.General;
        return new SettingsPageModel(
            "desktop",
            "Desktop & Dock",
            "Your desktop, the Dock and what the bar shows.",
            [
                new SettingsGroupModel("desktop", "Desktop",
                [
                    new SettingsRowModel("desktop:tone", "Desktop colour", "The plain colour behind your windows.",
                        Below: _ => HStack(Space.Sm)[
                            PrefButton(state, "tone-cream", "Cream", state.DesktopTone == "cream", themeMode: state.ThemeMode, desktopTone: "cream"),
                            PrefButton(state, "tone-sand", "Sand", state.DesktopTone == "sand", themeMode: state.ThemeMode, desktopTone: "sand"),
                            PrefButton(state, "tone-peat", "Peat", state.DesktopTone == "peat", themeMode: state.ThemeMode, desktopTone: "peat"),
                            PrefButton(state, "tone-ink", "Ink", state.DesktopTone == "ink", themeMode: state.ThemeMode, desktopTone: "ink")
                        ]),
                    new SettingsRowModel("desktop:style-preset", "Style", "Choose how IntoChat looks.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.StylePreset, "Style preset", state.StylePreset,
                            [.. SettingChoices.StylePresets.Select(static c => new ComboBoxOption(c.Id, c.Label))])),
                    new SettingsRowModel("desktop:bar-layout", "Bar layout", "Where the system bar and Dock sit.",
                        Control: ctx => SettingsControls.InlineComboBox(
                            ctx.Children, state.Variables, SettingsControls.BarLayout, "Bar layout", state.BarLayout,
                            [.. SettingChoices.BarLayouts.Select(static c => new ComboBoxOption(c.Id, c.Label))])),
                ]),
                new SettingsGroupModel("appearance", "Size & motion",
                [
                    new SettingsRowModel("desktop:density", "Density", "How much space rows and controls take.",
                        Below: _ => Pills("density", DensityChoices, state.Density, "density")),
                    new SettingsRowModel("desktop:radius", "Corners", "How rounded controls and surfaces are.",
                        Below: _ => Pills("radius", RadiusChoices, state.Radius, "radius")),
                    new SettingsRowModel("desktop:motion", "Motion", "How much animation the shell uses.",
                        Below: _ => Pills("motion", MotionChoices, state.Motion, "motion")),
                    new SettingsRowModel("desktop:accent", "Accent", "The colour used for actions and focus.",
                        Below: _ => Pills("accent", AccentChoices, state.Accent, "accent")),
                ]),
                new SettingsGroupModel("bar", "Bar",
                [
                    new SettingsRowModel("desktop:bar-notifications", "Notifications",
                        "Show approvals and mentions in the bar.",
                        Control: ctx => SettingsControls.InlineToggle(
                            ctx.Children, state.Variables, "bar-notifications", "Show notifications in the bar", state.ShowOsBarNotifications,
                            Sends(new SettingsSetToggle("bar-notifications", state.ShowOsBarNotifications)))),
                    new SettingsRowModel("desktop:bar-compute", "Tokens and compute",
                        "Show today's token count and spend in the bar.",
                        Control: ctx => SettingsControls.InlineToggle(
                            ctx.Children, state.Variables, "bar-compute", "Show tokens and compute in the bar", state.ShowOsBarComputeMeter,
                            Sends(new SettingsSetToggle("bar-compute", state.ShowOsBarComputeMeter)))),
                    new SettingsRowModel("desktop:bar-clock", "Clock and schedule",
                        "Show the clock and the next schedule item in the bar.",
                        Control: ctx => SettingsControls.InlineToggle(
                            ctx.Children, state.Variables, "bar-clock", "Show clock and schedule in the bar", state.ShowOsBarClock,
                            Sends(new SettingsSetToggle("bar-clock", state.ShowOsBarClock)))),
                ]),
            ]);
    }

    private static Node Pills(string key, (string Id, string Label)[] choices, string selected, string appearanceKey) =>
        HStack(Space.Sm, [
            .. choices.Select(choice => (selected == choice.Id
                    ? PrimaryButton(choice.Label)
                    : Button(choice.Label))
                .Key($"appearance:{key}:{choice.Id}")
                .Small()
                .Style(OsMixStyles.FilterPill(selected == choice.Id))
                .Sends(new SettingsSetAppearance(appearanceKey, choice.Id))
                .ToNode())
        ]);

    private static IReadOnlyList<ComboBoxOption> ComboOptions(IReadOnlyList<SettingChoice> choices, string? current)
    {
        var options = choices.Select(static c => new ComboBoxOption(c.Id, c.Label)).ToList();
        if (!string.IsNullOrWhiteSpace(current) && !options.Any(option => string.Equals(option.Id, current, StringComparison.Ordinal)))
        {
            options.Insert(0, new ComboBoxOption(current, current));
        }

        return options;
    }

    private static SettingsSavePreferences PrefSave(
        GeneralAppearanceState state,
        string? model = null,
        string? preset = null,
        string? barLayout = null,
        string? themeMode = null,
        string? desktopTone = null)
    {
        var styled = preset != null || barLayout != null || themeMode != null || desktopTone != null;
        var moded = themeMode != null || desktopTone != null;
        return new SettingsSavePreferences(
            DisplayName: state.DisplayName,
            Theme: null,
            DefaultModel: model,
            StylePreset: styled ? preset ?? state.StylePreset : null,
            BarLayout: styled ? barLayout ?? state.BarLayout : null,
            ThemeMode: moded ? themeMode ?? state.ThemeMode : null,
            DesktopTone: desktopTone);
    }

    private static Node PrefButton(
        GeneralAppearanceState state,
        string id,
        string label,
        bool selected,
        string? model = null,
        string? preset = null,
        string? barLayout = null,
        string? themeMode = null,
        string? desktopTone = null,
        string? icon = null) =>
        (selected ? PrimaryButton(label, icon) : Button(label, icon))
            .Key(id)
            .Small()
            .Style(OsMixStyles.FilterPill(selected))
            .Sends(PrefSave(state, model, preset, barLayout, themeMode, desktopTone))
            .ToNode();
}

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

/// <summary>The one writer of the appearance aggregate and the profile snapshot.</summary>
public sealed class AppearanceDomain(BrainPreferenceStore? preferenceStore = null)
{
    public async Task<GeneralAppearanceState> HydrateAsync(SettingsTurn turn, GeneralAppearanceState current, UserSettingsState? user)
    {
        var next = user is not null ? current.HydrateFrom(user) : current;
        return next with { InoStopped = InoStopStatus.Of(await DangerDomain.TryReadPostureAsync(turn)), ConfirmingInoStop = false };
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ReloadPreferencesAsync(SettingsTurn turn, SettingsAppState state)
    {
        var general = await HydrateAsync(turn, state.General, await turn.TryReadUserSettingsAsync());
        return (state with { General = general }, new SettingsActionResult($"Settings ({general.DisplayName} · {general.Theme} · {general.DefaultModel})"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SavePreferencesAsync(
        SettingsTurn turn, SettingsAppState state, SettingsSavePreferences request)
    {
        string?[] fields =
        [
            request.DisplayName, request.Theme, request.DefaultModel, request.StylePreset, request.BarLayout,
            request.ThemeMode, request.DesktopTone, request.Language, request.TimeZone, request.DateFormat,
        ];
        if (fields.All(static v => v is null)) { return (state, new SettingsActionResult("Nothing to save.")); }

        var current = await turn.TryReadUserSettingsAsync() is { } stored ? state.General.HydrateFrom(stored) : state.General;
        var check = current.ApplyPreferences(
            request.DisplayName, request.Theme, request.DefaultModel, request.StylePreset, request.BarLayout, request.ThemeMode, request.DesktopTone);
        if (check.IsRefused) { return (state with { General = current }, SettingsActionResult.Refused(check.Rejection!)); }
        if (fields.All(string.IsNullOrWhiteSpace)) { return (state with { General = current }, new SettingsActionResult("Nothing to save.")); }

        var store = preferenceStore ?? new BrainPreferenceStore(turn.UserSettings);
        var updated = await store.SaveAsync(request, current);
        return (
            state with { General = current.HydrateFrom(updated) },
            new SettingsActionResult($"Saved: {updated.DisplayName} ({updated.Theme}, {updated.DefaultModel}, {updated.StylePreset}, {updated.BarLayout})"));
    }

    /// <summary>Writes one visual extra through the one appearance aggregate; false when the key is not an appearance value.</summary>
    public async Task<bool> ApplyAppearanceAsync(SettingsTurn turn, SettingsSetAppearance request)
    {
        var store = preferenceStore ?? new BrainPreferenceStore(turn.UserSettings);
        return await store.ApplyAppearanceAsync(turn.OptionalAppearance, request.Key, request.Value);
    }

    public async Task<SettingsAppState?> HandleToggledAsync(SettingsTurn turn, SettingsAppState state, string key, bool isOn)
    {
        var nextGeneral = state.General.ApplyBarToggle(key, isOn);
        if (nextGeneral == state.General) { return null; }
        if (!await turn.TrySetToggleVariableAsync(key, isOn))
        {
            const string notSaved = "Not saved: the bar toggle could not be written to this brain.";
            return state with
            {
                Status = notSaved,
                LastRejection = new Rejected("settings.set-toggle", ["persistence-failed"], [notSaved]),
            };
        }
        return state with { General = nextGeneral, LastRejection = null };
    }

    public static SettingsSavePreferences? BuildSelectionSave(GeneralAppearanceState general, string? key, string selectedId) => key switch
    {
        SettingsControls.ThemeMode when selectedId != general.ThemeMode
            => new SettingsSavePreferences(ThemeMode: selectedId),
        SettingsControls.Language when selectedId != general.Language
            => new SettingsSavePreferences(Language: selectedId),
        SettingsControls.TimeZoneChoice when selectedId != general.TimeZone
            => new SettingsSavePreferences(TimeZone: selectedId),
        SettingsControls.DateFormatChoice when selectedId != general.DateFormat
            => new SettingsSavePreferences(DateFormat: selectedId),
        SettingsControls.StylePreset when selectedId != general.StylePreset
            => new SettingsSavePreferences(StylePreset: selectedId),
        SettingsControls.BarLayout when selectedId != general.BarLayout
            => new SettingsSavePreferences(BarLayout: selectedId),
        _ => null,
    };
}
