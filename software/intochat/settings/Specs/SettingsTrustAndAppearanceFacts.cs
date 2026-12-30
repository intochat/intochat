using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Testing;
using IntoChat.Updates;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

public sealed class SettingsTrustAndAppearanceFacts
{
    private static readonly string[] UnbackedToggleFlags =
    [
        "apps.narrowed",
        "apps.shared-memory",
        "apps.ask-destructive",
        "artcraft.direct-save",
        "artcraft.sync-theme",
        "artcraft.mesh-collab",
        "artcraft.file-assoc",
        "files.mount-gdrive",
        "voice.auto-transcribe",
        "voice.noise-suppression",
        "voice.natural-tts",
        "people.room-safe-ai",
        "people.require-2fa",
        "notifications.banners",
        "notifications.quiet-hours",
        "notifications.sounds",
        "keyboard.command-center",
        "keyboard.new-chat",
        "keyboard.settings",
    ];

    [Fact]
    public async Task AppearanceScreen_PersistsPreferences_ToUserSettings()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner",
            ct: ct);

        var settingsScreen = host.Brain.Get<ISettingsScreen>("default");
        using (OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new DigitalBrain.BrainId("owner"), "owner")))
        {
            await settingsScreen.Dispatch(ScreenCommands.Sends(new SelectSettingsPane("appearance")));
            _ = await settingsScreen.Open();
            await settingsScreen.Dispatch(ScreenCommands.Sends(new SetThemeModeSignal("dark")) with { Target = "appearance" });
            await settingsScreen.Dispatch(ScreenCommands.Sends(new SetStylePresetSignal("nordic-slate")) with { Target = "appearance" });
            await settingsScreen.Dispatch(ScreenCommands.Sends(new SetDensitySignal("compact")) with { Target = "appearance" });
            await settingsScreen.Dispatch(ScreenCommands.Sends(new ToggleReducedMotionSignal(true)) with { Target = "appearance" });
        }

        var view = await settingsScreen.ReadChild("appearance");
        Assert.NotNull(view);
        var json = view.View.GetRawText();
        Assert.Contains("\"statusKind\":0", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"statusKind\":2", json, StringComparison.OrdinalIgnoreCase);

        var settings = await host.Get<IUserSettings>(
            new DigitalBrain.NeuronId(new DigitalBrain.BrainId("owner"), "os.settings", IUserSettings.DefaultKey)).Read();
        var mapped = AppearanceSettingsMapping.From(settings);
        Assert.Equal(ThemeMode.Dark, mapped.Mode);
        Assert.Equal(StylePreset.NordicSlate, mapped.Preset);
        Assert.Equal("compact", mapped.Density);
        Assert.Equal("reduced", mapped.Motion);
    }

    [Fact]
    public async Task AppearanceScreen_SurfacesErrorPill_WhenUserSettingsPatchFails()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: ct);

        // Dispatching without an authenticated same-brain caller causes UserSettings.Patch
        // to fail with UnauthorizedAccessException; AppearanceScreen must surface StatusKind.Error
        // instead of swallowing the exception and reporting StatusKind.Done.
        var appearance = host.Brain.Get<IAppearanceScreen>("appearance");
        await appearance.Dispatch(ScreenCommands.Sends(new SetThemeModeSignal("dark")));

        var view = await appearance.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();
        Assert.Contains("Failed to save appearance preference", json, StringComparison.Ordinal);
        Assert.Contains("\"statusKind\":2", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"statusKind\":0", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GeneralSettingsScreen_RendersErrorPill_ForUpdateErrorAndMissingUpdater()
    {
        var state = new InMemoryPersistentState<GeneralSettingsState>();
        var screenWithoutUpdater = new GeneralSettingsScreen(state, appUpdater: null);

        await screenWithoutUpdater.On(new CheckForUpdatesSignal());
        Assert.True(state.State.StatusIsError);
        var noUpdaterJson = ViewValidation.Serialize(screenWithoutUpdater.Preview(state.State));
        Assert.Contains("\"statusKind\":2", noUpdaterJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"statusKind\":0", noUpdaterJson, StringComparison.OrdinalIgnoreCase);

        await screenWithoutUpdater.On(new ApplyUpdateAndRestartSignal());
        Assert.True(state.State.StatusIsError);

        await screenWithoutUpdater.On(new SetAutoUpdatesSignal(false));
        Assert.True(state.State.StatusIsError);

        var errorUpdater = new FakeAppUpdater(new AppUpdateStatus(
            CurrentVersion: "1.0.0",
            Phase: AppUpdatePhase.Error,
            AvailableVersion: null,
            DownloadProgress: 0,
            AutoUpdatesEnabled: true,
            Error: "Network unreachable"));
        var errorState = new InMemoryPersistentState<GeneralSettingsState>();
        var screenWithErrorUpdater = new GeneralSettingsScreen(errorState, appUpdater: errorUpdater);
        await screenWithErrorUpdater.On(new CheckForUpdatesSignal());
        Assert.True(errorState.State.StatusIsError);
        var errorJson = ViewValidation.Serialize(screenWithErrorUpdater.Preview(errorState.State));
        Assert.Contains("Network unreachable", errorJson, StringComparison.Ordinal);
        Assert.Contains("\"statusKind\":2", errorJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"statusKind\":0", errorJson, StringComparison.OrdinalIgnoreCase);

        var okUpdater = new FakeAppUpdater(new AppUpdateStatus(
            CurrentVersion: "1.0.0",
            Phase: AppUpdatePhase.UpToDate,
            AvailableVersion: null,
            DownloadProgress: 0,
            AutoUpdatesEnabled: true,
            Error: null));
        var okState = new InMemoryPersistentState<GeneralSettingsState>();
        var screenWithOkUpdater = new GeneralSettingsScreen(okState, appUpdater: okUpdater);
        await screenWithOkUpdater.On(new CheckForUpdatesSignal());
        Assert.False(okState.State.StatusIsError);
        var okJson = ViewValidation.Serialize(screenWithOkUpdater.Preview(okState.State));
        Assert.Contains("\"statusKind\":0", okJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GeneralSettingsScreen_RelabelsVoiceCallLanguageDynamically_AndGatesLaunchOnStartup()
    {
        var state = new InMemoryPersistentState<GeneralSettingsState>();
        var screen = new GeneralSettingsScreen(state);

        var initialJson = ViewValidation.Serialize(screen.Preview(state.State));
        Assert.DoesNotContain("row:launch-startup", initialJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:launch-startup", initialJson, StringComparison.Ordinal);
        Assert.Contains("Voice Call Language (English \\u2014 US)", initialJson, StringComparison.Ordinal);
        Assert.Contains("voice calls", initialJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Applies to Chat, Settings, and all built-in software", initialJson, StringComparison.Ordinal);

        await screen.On(new SetDisplayLanguageSignal("uk-UA"));
        Assert.Equal("uk-UA", state.State.Language);
        Assert.False(state.State.StatusIsError);
        var updatedJson = ViewValidation.Serialize(screen.Preview(state.State));
        Assert.Contains("Voice Call Language (Ukrainian)", updatedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Display Language (English \\u2014 US)", updatedJson, StringComparison.Ordinal);

        var previousLaunch = state.State.LaunchOnStartup;
        await screen.On(new SetLaunchOnStartupSignal(!previousLaunch));
        Assert.Equal(previousLaunch, state.State.LaunchOnStartup);
        Assert.True(state.State.StatusIsError);
        var gatedJson = ViewValidation.Serialize(screen.Preview(state.State));
        Assert.Contains("\"statusKind\":2", gatedJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SettingsScreen_GatesAllUnbackedControlsAndSignals_WithoutFakeSuccess()
    {
        var state = new InMemoryPersistentState<SettingsShellState>();
        var screen = new SettingsScreen(state);

        foreach (var flag in UnbackedToggleFlags)
        {
            await screen.On(new ToggleSettingFlagSignal(flag, true));
            Assert.False(state.State.LastActionOk, $"Expected unbacked flag '{flag}' to set LastActionOk = false.");
        }

        await screen.On(new SetVoiceVadSensitivitySignal(85));
        Assert.False(state.State.LastActionOk);
        Assert.Equal(65, state.State.VadSensitivity);

        await screen.On(new TriggerDangerActionSignal("reset-cache"));
        Assert.False(state.State.LastActionOk);

        await screen.On(new TriggerDangerActionSignal("delete-workspace"));
        Assert.False(state.State.LastActionOk);

        await screen.On(new OpenPgAdminSignal());
        Assert.False(state.State.LastActionOk);

        await screen.On(new ImportSqliteToDataStudioSignal("test.sqlite"));
        Assert.False(state.State.LastActionOk);

        var voiceJson = ViewValidation.Serialize(new View("Voice", SettingsWorkspaceAndSystemPanes.RenderVoice(state.State, [])));
        Assert.DoesNotContain("slider:voice-vad", voiceJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:auto-transcribe", voiceJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:noise-suppression", voiceJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:natural-tts", voiceJson, StringComparison.Ordinal);
        Assert.Contains("toggle:caramel2-mlx", voiceJson, StringComparison.Ordinal);

        var filesJson = ViewValidation.Serialize(new View("Files", SettingsVaultAndAccessPanes.RenderFiles(state.State, [])));
        Assert.DoesNotContain("btn:open-pgadmin", filesJson, StringComparison.Ordinal);
        Assert.DoesNotContain("btn:import-sqlite-datastudio", filesJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:mount-gdrive", filesJson, StringComparison.Ordinal);
        Assert.Contains("toggle:lease-downloads", filesJson, StringComparison.Ordinal);
        Assert.Contains("btn:export-encrypted-backup", filesJson, StringComparison.Ordinal);

        var dangerJson = ViewValidation.Serialize(new View("Danger", SettingsWorkspaceAndSystemPanes.RenderDanger(state.State)));
        Assert.DoesNotContain("btn:danger-reset-cache", dangerJson, StringComparison.Ordinal);
        Assert.DoesNotContain("btn:danger-delete-workspace", dangerJson, StringComparison.Ordinal);
        Assert.Contains("btn:danger-export", dangerJson, StringComparison.Ordinal);

        var peopleJson = ViewValidation.Serialize(new View("People", SettingsWorkspaceAndSystemPanes.RenderPeople(state.State, [])));
        Assert.DoesNotContain("toggle:room-safe-ai", peopleJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:require-2fa", peopleJson, StringComparison.Ordinal);

        var keyboardJson = ViewValidation.Serialize(new View("Keyboard", SettingsWorkspaceAndSystemPanes.RenderKeyboard(state.State)));
        Assert.DoesNotContain("toggle:kb-command-center", keyboardJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:kb-new-chat", keyboardJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:kb-settings", keyboardJson, StringComparison.Ordinal);

        var notificationsJson = ViewValidation.Serialize(new View("Notifications", SettingsWorkspaceAndSystemPanes.RenderNotifications(state.State)));
        Assert.DoesNotContain("toggle:desktop-banners", notificationsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:quiet-hours", notificationsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:sound-effects", notificationsJson, StringComparison.Ordinal);

        var appsJson = ViewValidation.Serialize(new View("Apps", SettingsVaultAndAccessPanes.RenderApps(state.State, [])));
        Assert.DoesNotContain("toggle:narrowed-permissions", appsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:shared-memory", appsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:ask-destructive", appsJson, StringComparison.Ordinal);

        var artCraftJson = ViewValidation.Serialize(new View("ArtCraft", SettingsVaultAndAccessPanes.RenderArtCraft(state.State, [])));
        Assert.DoesNotContain("toggle:artcraft-direct-save", artCraftJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:artcraft-sync-theme", artCraftJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:artcraft-mesh-collab", artCraftJson, StringComparison.Ordinal);
        Assert.DoesNotContain("toggle:artcraft-file-assoc", artCraftJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsScreen_AndGeneralSettingsScreen_KeepBackedControlsFunctional()
    {
        var settingsState = new InMemoryPersistentState<SettingsShellState>();
        var settingsScreen = new SettingsScreen(settingsState);

        await settingsScreen.On(new ToggleSettingFlagSignal("files.lease-downloads", false));
        Assert.True(settingsState.State.LastActionOk);
        Assert.False(settingsState.State.LeaseDownloadsFolder);

        await settingsScreen.On(new ToggleSettingFlagSignal("voice.caramel2-mlx", true));
        Assert.True(settingsState.State.LastActionOk);
        Assert.True(settingsState.State.Caramel2MlxEnabled);

        await settingsScreen.On(new SetVoiceSttModelSignal("moonshine-tiny"));
        Assert.True(settingsState.State.LastActionOk);
        Assert.Equal("moonshine-tiny", settingsState.State.VoiceSttModel);

        await settingsScreen.On(new SetVoiceTtsModelSignal("piper-vits"));
        Assert.True(settingsState.State.LastActionOk);
        Assert.Equal("piper-vits", settingsState.State.VoiceTtsModel);

        await settingsScreen.On(new ExportEncryptedBackupSignal());
        Assert.True(settingsState.State.LastActionOk);

        var generalState = new InMemoryPersistentState<GeneralSettingsState>();
        var generalScreen = new GeneralSettingsScreen(generalState);
        await generalScreen.On(new SetGeneralDisplayName("Ada Lovelace"));
        await generalScreen.On(new SetGeneralHandle("ada"));
        await generalScreen.On(new SetGeneralBio("Computing pioneer"));

        Assert.Equal("Ada Lovelace", generalState.State.DisplayName);
        Assert.Equal("ada", generalState.State.Handle);
        Assert.Equal("Computing pioneer", generalState.State.Bio);
        Assert.False(generalState.State.StatusIsError);
    }

    private sealed class FakeAppUpdater(AppUpdateStatus status) : IAppUpdater
    {
        public Task<AppUpdateStatus> GetStatusAsync(CancellationToken ct = default) => Task.FromResult(status);
        public Task<AppUpdateStatus> CheckForUpdatesAsync(CancellationToken ct = default) => Task.FromResult(status);
        public Task<AppUpdateStatus> ApplyUpdateAsync(bool restart = true, CancellationToken ct = default) => Task.FromResult(status);
        public Task<AppUpdateStatus> SetAutoUpdatesAsync(bool enabled, CancellationToken ct = default) => Task.FromResult(status);
    }
}
