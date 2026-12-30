using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Updates;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Panes;

[GenerateSerializer, Alias("settings.general-state")]
internal sealed record GeneralSettingsState(
    [property: Id(0)] string DisplayName = "Owner",
    [property: Id(1)] string Handle = "owner",
    [property: Id(2)] string Bio = "",
    [property: Id(3)] bool CompanionOrbEnabled = true,
    [property: Id(4)] string CompanionMascot = "ino",
    [property: Id(5)] string? Status = null,
    [property: Id(6)] bool LaunchOnStartup = true,
    [property: Id(7)] string Language = "en-US",
    [property: Id(8)] bool AutoUpdates = true,
    [property: Id(9)] string AssistantName = "Ino",
    [property: Id(10)] string CurrentVersion = "0.0.0-dev",
    [property: Id(11)] string UpdatePhase = "Idle",
    [property: Id(12)] string? AvailableVersion = null,
    [property: Id(13)] int DownloadProgress = 0)
{
    public GeneralSettingsState() : this("Owner", "owner", "", true, "ino", null, true, "en-US", true, "Ino", "0.0.0-dev", "Idle", null, 0) { }
}

[Signal("settings.general.set-assistant-name")]
public sealed record SetGeneralAssistantName(string Value = "") : Signal;

[Signal("settings.general.set-display-name")]
public sealed record SetGeneralDisplayName(string Value = "") : Signal;

[Signal("settings.general.set-handle")]
public sealed record SetGeneralHandle(string Value = "") : Signal;

[Signal("settings.general.set-bio")]
public sealed record SetGeneralBio(string Value = "") : Signal;

[Signal("settings.general.toggle-companion")]
public sealed record ToggleCompanionOrb(bool Enabled) : Signal;

[Signal("settings.general.select-mascot")]
public sealed record SelectCompanionMascotSignal(string Value = "ino") : Signal;

[Signal("settings.general.set-launch-startup")]
public sealed record SetLaunchOnStartupSignal(bool Enabled) : Signal;

[Signal("settings.general.set-language")]
public sealed record SetDisplayLanguageSignal(string Value = "en-US") : Signal;

[Signal("settings.general.set-auto-updates")]
public sealed record SetAutoUpdatesSignal(bool Enabled) : Signal;

[Signal("settings.general.check-updates")]
public sealed record CheckForUpdatesSignal() : Signal;

[Signal("settings.general.apply-update")]
public sealed record ApplyUpdateAndRestartSignal() : Signal;

[GrainType("settings.general")]
internal sealed class GeneralSettingsScreen(
    [PersistentState("settings-general", "brain-state")] IPersistentState<GeneralSettingsState> state,
    IAppUpdater? appUpdater = null)
    : Screen<GeneralSettingsState>(state), IGeneralSettingsScreen
{
    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        if (appUpdater is not null)
        {
            var status = await appUpdater.GetStatusAsync(cancellationToken);
            await Show(ApplyUpdateStatus(State, status));
        }
    }
    private static readonly ComboBoxOption[] Languages =
    [
        new("en-US", "English — US"),
        new("uk-UA", "Ukrainian"),
        new("de-DE", "Deutsch"),
        new("ja-JP", "Japanese"),
    ];

    protected override View Render(GeneralSettingsState s) => new("General",
        Layout.VStack(
            Space.Lg,
            new Heading("General", 2, "Language, startup preferences, and owner profile."),
            new SettingSection(
                Key: "section:startup",
                Eyebrow: "System & Startup",
                Children:
                [
                    new SettingRow(
                        Key: "row:launch-startup",
                        Title: "Launch IntoChat OS on Startup",
                        Description: "Starts background Kernel and system tray companion automatically.",
                        Control: new Toggle("toggle:launch-startup", "Launch on Startup", s.LaunchOnStartup, Sends(new SetLaunchOnStartupSignal(!s.LaunchOnStartup)))),
                    new SettingRow(
                        Key: "row:display-language",
                        Title: "Display Language (English — US)",
                        Description: "Applies to Chat, Settings, and all built-in software.",
                        Control: new Select("select:language", "Language", s.Language, Languages, Sends(new SetDisplayLanguageSignal()))),
                    new SettingRow(
                        Key: "row:auto-updates",
                        Title: $"Automatic Updates (v{s.CurrentVersion})",
                        Description: FormatUpdateDescription(s),
                        Control: new Toggle("toggle:auto-updates", "Auto Updates", s.AutoUpdates, Sends(new SetAutoUpdatesSignal(!s.AutoUpdates)))),
                    new SettingRow(
                        Key: "row:update-actions",
                        Title: "Software Updates",
                        Description: s.UpdatePhase == nameof(AppUpdatePhase.ReadyToApply) && !string.IsNullOrWhiteSpace(s.AvailableVersion)
                            ? $"IntoChat OS v{s.AvailableVersion} is downloaded and ready. It installs automatically on quit, or restart now."
                            : "Check GitHub Releases for signed delta updates.",
                        Control: Layout.HStack(
                            Space.Sm,
                            new Button("btn:check-updates", "Check for Updates", Variant: ButtonVariant.Secondary).Sends(new CheckForUpdatesSignal()),
                            s.UpdatePhase == nameof(AppUpdatePhase.ReadyToApply)
                                ? new Button("btn:apply-update", "Restart to Update", Variant: ButtonVariant.Primary).Sends(new ApplyUpdateAndRestartSignal())
                                : null)),
                ]),
            Layout.Panel(
                key: "panel:profile",
                title: "Owner Profile",
                child: Layout.VStack(
                    Space.Md,
                    new TextBox(Key: "textbox:display-name", Label: "Display Name", Value: s.DisplayName, Placeholder: "Your name", OnSubmit: Sends(new SetGeneralDisplayName())),
                    new TextBox(Key: "textbox:handle", Label: "Handle", Value: s.Handle, Placeholder: "owner", OnSubmit: Sends(new SetGeneralHandle())),
                    new TextBox(Key: "textbox:bio", Label: "Bio", Kind: TextBoxKind.Multiline, Value: s.Bio, Placeholder: "Short bio", OnSubmit: Sends(new SetGeneralBio())))),
            new SettingSection(
                Key: "section:help-support",
                Eyebrow: "Help & Support",
                Children:
                [
                    new SettingRow(
                        Key: "row:help-docs",
                        Title: "Documentation",
                        Description: "Guides, architecture references, and troubleshooting for IntoChat OS.",
                        Control: new Button("btn:help-docs", "Open Docs", Intent: new Intent(IntentKind.OpenUrl, "https://intochat.ai/docs"), Variant: ButtonVariant.Secondary, Icon: "book-open").WithSize(ControlSize.Sm)),
                    new SettingRow(
                        Key: "row:help-shortcuts",
                        Title: "Keyboard Shortcuts",
                        Description: "Quick reference for Command Center, chat, and window hotkeys (Ctrl + Shift + /).",
                        Control: new Button("btn:help-shortcuts", "View Shortcuts", Intent: new Intent(IntentKind.OpenWindow, "shortcuts"), Variant: ButtonVariant.Secondary, Icon: "keyboard").WithSize(ControlSize.Sm)),
                    new SettingRow(
                        Key: "row:help-report-issue",
                        Title: "Report an Issue",
                        Description: "File a bug report or feature request on GitHub Issues.",
                        Control: new Button("btn:help-report-issue", "Report Issue", Intent: new Intent(IntentKind.OpenUrl, "https://github.com/intochat/intochat/issues"), Variant: ButtonVariant.Secondary, Icon: "bug").WithSize(ControlSize.Sm)),
                ]),
            s.Status is { Length: > 0 } status ? new StatusPill(StatusKind.Done, status) : null));

    [On]
    public async Task On(SetGeneralDisplayName msg)
    {
        var name = msg.Value.Trim();
        if (name.Length == 0) { return; }
        await TryUpdateSettingsAsync(s => s.Patch(new PreferencesPatch(DisplayName: name)));
        await Show(State with { DisplayName = name, Status = "Display name updated." });
    }

    [On]
    public async Task On(SetGeneralAssistantName msg)
    {
        var name = msg.Value.Trim();
        if (name.Length == 0) { return; }
        if (IsAttached)
        {
            try
            {
                await ResolveContract<IAgentDirectory>(new NeuronId(Id.Brain, IAgentDirectory.TypeName, IAgentDirectory.DefaultKey))
                    .RenamePrimaryAsync(name);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
        }

        await Show(State with { AssistantName = name, Status = $"Assistant renamed to {name}." });
    }

    [On]
    public async Task On(SetGeneralHandle msg)
    {
        var handle = msg.Value.Trim();
        if (handle.Length == 0) { return; }
        await TryUpdateProfileAsync(p => p.UpdateProfile(handle, State.DisplayName, State.Bio, []));
        await Show(State with { Handle = handle, Status = "Handle updated." });
    }

    [On]
    public async Task On(SetGeneralBio msg)
    {
        var bio = msg.Value.Trim();
        await TryUpdateProfileAsync(p => p.UpdateProfile(State.Handle, State.DisplayName, bio, []));
        await Show(State with { Bio = bio, Status = "Bio updated." });
    }

    [On]
    public async Task On(ToggleCompanionOrb msg)
    {
        await TryUpdateCompanionAsync(c => c.SetEnabled(msg.Enabled));
        await Show(State with { CompanionOrbEnabled = msg.Enabled, Status = msg.Enabled ? "Floating companion enabled." : "Floating companion hidden." });
    }

    [On]
    public async Task On(SelectCompanionMascotSignal msg)
    {
        var mascot = string.IsNullOrWhiteSpace(msg.Value) ? "ino" : msg.Value.Trim().ToLowerInvariant();
        await TryUpdateCompanionAsync(c => c.SelectMascot(mascot));
        await Show(State with { CompanionMascot = mascot, Status = $"Companion set to {mascot}." });
    }

    [On]
    public Task On(SetLaunchOnStartupSignal msg)
        => Show(State with { LaunchOnStartup = msg.Enabled, Status = msg.Enabled ? "Launch on startup enabled." : "Launch on startup disabled." });

    [On]
    public async Task On(SetDisplayLanguageSignal msg)
    {
        var lang = string.IsNullOrWhiteSpace(msg.Value) ? "en-US" : msg.Value.Trim();
        await TryUpdateSettingsAsync(s => s.SetPreferences(language: lang));
        await Show(State with { Language = lang, Status = $"Display language set to {lang}." });
    }

    [On]
    public async Task On(SetAutoUpdatesSignal msg)
    {
        var next = State with { AutoUpdates = msg.Enabled, Status = msg.Enabled ? "Automatic updates enabled." : "Automatic updates paused." };
        if (appUpdater is not null)
        {
            var status = await appUpdater.SetAutoUpdatesAsync(msg.Enabled);
            next = ApplyUpdateStatus(next, status);
        }

        await Show(next);
    }

    [On]
    public async Task On(CheckForUpdatesSignal msg)
    {
        _ = msg;
        if (appUpdater is null)
        {
            await Show(State with { Status = "Update service unavailable in this session." });
            return;
        }

        var status = await appUpdater.CheckForUpdatesAsync();
        var summary = status.Phase switch
        {
            AppUpdatePhase.ReadyToApply => $"Update v{status.AvailableVersion} downloaded and ready to install.",
            AppUpdatePhase.UpToDate => $"IntoChat OS v{status.CurrentVersion} is up to date.",
            AppUpdatePhase.NotInstalled => $"Running v{status.CurrentVersion} (portable/dev mode).",
            AppUpdatePhase.Error => $"Update check failed: {status.Error}",
            _ => $"Update status: {status.Phase}.",
        };
        await Show(ApplyUpdateStatus(State, status) with { Status = summary });
    }

    [On]
    public async Task On(ApplyUpdateAndRestartSignal msg)
    {
        _ = msg;
        if (appUpdater is null)
        {
            await Show(State with { Status = "Update service unavailable in this session." });
            return;
        }

        var status = await appUpdater.ApplyUpdateAsync(restart: true);
        await Show(ApplyUpdateStatus(State, status) with { Status = "Applying update and restarting IntoChat OS…" });
    }

    private static GeneralSettingsState ApplyUpdateStatus(GeneralSettingsState current, AppUpdateStatus status) => current with
    {
        AutoUpdates = status.AutoUpdatesEnabled,
        CurrentVersion = string.IsNullOrWhiteSpace(status.CurrentVersion) ? current.CurrentVersion : status.CurrentVersion,
        UpdatePhase = status.Phase.ToString(),
        AvailableVersion = status.AvailableVersion,
        DownloadProgress = status.DownloadProgress,
    };

    private static string FormatUpdateDescription(GeneralSettingsState s) => s.UpdatePhase switch
    {
        nameof(AppUpdatePhase.Downloading) => $"Downloading v{s.AvailableVersion} ({s.DownloadProgress}%)…",
        nameof(AppUpdatePhase.ReadyToApply) => $"v{s.AvailableVersion} ready — installs automatically on quit or click Restart to Update.",
        nameof(AppUpdatePhase.UpToDate) => "Up to date. Signed delta updates download automatically in the background.",
        nameof(AppUpdatePhase.Checking) => "Checking GitHub Releases for updates…",
        _ => "Downloads signed IntoChat OS delta updates in the background.",
    };

    private async Task TryUpdateSettingsAsync(Func<IUserSettings, Task> action)
    {
        if (!IsAttached) { return; }
        try { await action(ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey))); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }

    private async Task TryUpdateProfileAsync(Func<IProfile, Task> action)
    {
        if (!IsAttached) { return; }
        try { await action(ResolveContract<IProfile>(new NeuronId(Id.Brain, "os.profile", "profile"))); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }

    private async Task TryUpdateCompanionAsync(Func<ICompanion, Task> action)
    {
        if (!IsAttached) { return; }
        try { await action(ResolveContract<ICompanion>(new NeuronId(Id.Brain, "os.companion", ICompanion.DefaultKey))); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
    }
}
