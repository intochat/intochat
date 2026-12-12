using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

public sealed class AppearanceSettingsFacts
{
    private static readonly BrainId Brain = new("local");

    [Fact]
    public async Task TheResolverReadsAndAppliesTheOneTypedAggregate()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));

        var user = os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", IUserSettings.DefaultKey));
        await user.SetPreferences("dark", "sand", "Norsk", "Europe/Oslo", "2026-10-17");
        await user.SetUiIdentity("linear-carbon", "split-top");

        var resolver = os.Get<IAppearanceSettings>(new NeuronId(Brain, "os.appearance", IAppearanceSettings.DefaultKey));
        var stored = await resolver.Read(TestContext.Current.CancellationToken);
        Assert.Equal(ThemeMode.Dark, stored.Mode);
        Assert.Equal(StylePreset.LinearCarbon, stored.Preset);
        Assert.Equal(DesktopTone.Sand, stored.Tone);
        Assert.Equal("Norsk", stored.Language);
        Assert.Equal("Europe/Oslo", stored.TimeZone);
        Assert.Equal("2026-10-17", stored.DateFormat);

        await resolver.Apply(new AppearanceSettings(
            ThemeMode.Light,
            StylePreset.CyberSynaptic,
            DesktopTone.Ink,
            "Deutsch",
            "Europe/Berlin",
            "10/17/2026"), cancellationToken: TestContext.Current.CancellationToken);

        var updated = await user.Read();
        Assert.Equal("light", updated.ThemeMode);
        Assert.Equal("cyber-synaptic", updated.StylePreset);
        Assert.Equal("ink", updated.DesktopTone);
        Assert.Equal("Deutsch", updated.Language);
        Assert.Equal("Europe/Berlin", updated.TimeZone);
        Assert.Equal("10/17/2026", updated.DateFormat);
        Assert.Equal("light", updated.Theme);
    }

    [Fact]
    public async Task SetBarLayoutChangesOnlyTheDockLayout()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var user = os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", IUserSettings.DefaultKey));

        await user.SetUiIdentity("nordic-tactical", "floating-glass");
        var updated = await user.SetBarLayout("compact-pill");

        Assert.Equal("nordic-tactical", updated.StylePreset);
        Assert.Equal("compact-pill", updated.BarLayout);
    }

    [Fact]
    public async Task GeneralShowsTheFormattedPreviewAndAnHonestLanguageNote()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var settings = await os.Install<SettingsApp>();

        await settings.Request("save-preferences", new SettingsSavePreferences(
            ThemeMode: "dark",
            TimeZone: "UTC",
            DateFormat: "2026-10-17",
            Language: "Norsk"));
        await settings.Request("navigate", new SettingsNavigate("general"));

        var json = await settings.ReadChildJsonAsync("general", Brain);
        Assert.Contains("general:preview", json, StringComparison.Ordinal);
        Assert.Contains("Norsk", json, StringComparison.Ordinal);
        Assert.Contains("interface text is still English", json, StringComparison.Ordinal);
        Assert.Contains("UTC", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheResolverReadsAndWritesTheVisualExtras()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var user = os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", IUserSettings.DefaultKey));
        var resolver = os.Get<IAppearanceSettings>(new NeuronId(Brain, "os.appearance", IAppearanceSettings.DefaultKey));

        await resolver.Apply(new AppearanceSettings(
            ThemeMode.Auto,
            StylePreset.WarmPaper,
            DesktopTone.Cream,
            "English",
            "UTC",
            "17 Oct 2026",
            Accent: "cobalt",
            Density: "compact",
            Radius: "pill",
            Motion: "reduced"), cancellationToken: TestContext.Current.CancellationToken);

        var stored = await resolver.Read(TestContext.Current.CancellationToken);
        Assert.Equal("cobalt", stored.Accent);
        Assert.Equal("compact", stored.Density);
        Assert.Equal("pill", stored.Radius);
        Assert.Equal("reduced", stored.Motion);

        var raw = await user.Read();
        Assert.Contains(raw.Variables ?? [], v => v.Key == AppearanceSettingsKeys.Accent && v.Value == "cobalt");
        Assert.Contains(raw.Variables ?? [], v => v.Key == AppearanceSettingsKeys.Density && v.Value == "compact");
        Assert.Contains(raw.Variables ?? [], v => v.Key == AppearanceSettingsKeys.Radius && v.Value == "pill");
        Assert.Contains(raw.Variables ?? [], v => v.Key == AppearanceSettingsKeys.Motion && v.Value == "reduced");
    }

    [Fact]
    public async Task DarkAndLightModesProjectTheLegacyThemeSlotAndAutoKeepsIt()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var user = os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", IUserSettings.DefaultKey));

        var dark = await user.SetPreferences("dark");
        Assert.Equal("dark", dark.ThemeMode);
        Assert.Equal("dark", dark.Theme);

        var auto = await user.SetPreferences("auto");
        Assert.Equal("auto", auto.ThemeMode);
        Assert.Equal("dark", auto.Theme);
    }

    [Fact]
    public void TheMapperIsTheOneGrammarBetweenStoredIdsAndTheAggregate()
    {
        var stored = new UserSettingsState(
            "Ada",
            "dark",
            "qwen3.5:4b",
            [],
            StylePreset: "nordic-tactical",
            ThemeMode: "light",
            DesktopTone: "peat",
            Language: "Deutsch",
            TimeZone: "Europe/Berlin",
            DateFormat: "10/17/2026");

        var appearance = AppearanceSettingsMapping.From(stored);
        Assert.Equal(ThemeMode.Light, appearance.Mode);
        Assert.Equal(StylePreset.NordicTactical, appearance.Preset);
        Assert.Equal(DesktopTone.Peat, appearance.Tone);
        Assert.Equal("Deutsch", appearance.Language);
        Assert.Equal("Europe/Berlin", appearance.TimeZone);
        Assert.Equal("10/17/2026", appearance.DateFormat);

        Assert.Equal("light", AppearanceSettingsMapping.Id(appearance.Mode));
        Assert.Equal("nordic-tactical", AppearanceSettingsMapping.Id(appearance.Preset));
        Assert.Equal("peat", AppearanceSettingsMapping.Id(appearance.Tone));
    }

    [Fact]
    public void UiFormatUsesTheResolvedDateFormatAndZone()
    {
        var value = new DateTimeOffset(2026, 10, 17, 15, 4, 0, TimeSpan.Zero);
        var format = new UiFormat(new AppearanceSettings(
            ThemeMode.Auto, StylePreset.WarmPaper, DesktopTone.Cream, "English", "UTC", "2026-10-17"));

        Assert.Equal("2026-10-17", format.Date(value));
        Assert.Equal("15:04", format.Time(value));
        Assert.Equal("UTC", format.TimeZoneLabel);
        Assert.Equal("2026-10-17  15:04  UTC", UiFormat.Preview(format, value));

        var slash = new UiFormat(new AppearanceSettings(
            ThemeMode.Auto, StylePreset.WarmPaper, DesktopTone.Cream, "English", "UTC", "10/17/2026"));
        Assert.Equal("10/17/2026", slash.Date(value));

        var longForm = new UiFormat(new AppearanceSettings(
            ThemeMode.Auto, StylePreset.WarmPaper, DesktopTone.Cream, "English", "UTC", "17 Oct 2026"));
        Assert.Equal("17 Oct 2026", longForm.Date(value));
    }

    [Fact]
    public void UiFormatFallsBackToUtcForAnUnknownZoneInsteadOfThrowing()
    {
        var value = new DateTimeOffset(2026, 10, 17, 15, 4, 0, TimeSpan.Zero);
        var format = new UiFormat(new AppearanceSettings(
            ThemeMode.Auto, StylePreset.WarmPaper, DesktopTone.Cream, "English", "Not/AZone", "2026-10-17"));

        Assert.Equal("2026-10-17", format.Date(value));
        Assert.Contains("UTC", format.TimeZoneLabel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GeneralExposesInlineSaveDisplayNameAndPersistedDensitySwitcher()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        var settings = await os.Install<SettingsApp>();

        await settings.SendChildCommandAsync(".", new SettingsInlineSave("display-name", "Ada Lovelace"), Brain);
        await settings.Request("set-appearance", new SettingsSetAppearance("density", "spacious"));

        var user = os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", IUserSettings.DefaultKey));
        var stored = await user.Read();
        Assert.Equal("Ada Lovelace", stored.DisplayName);
        Assert.Contains(stored.Variables ?? [], v => v.Key == AppearanceSettingsKeys.Density && v.Value == "spacious");

        var json = await settings.ReadChildJsonAsync("general", Brain);
        Assert.Contains("general:display-name-input", json, StringComparison.Ordinal);
        Assert.Contains("uiInlineSave", json, StringComparison.Ordinal);
        Assert.Contains("appearance:general-density:spacious", json, StringComparison.Ordinal);
    }
}
