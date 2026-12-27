using IntoChat.Sdk.Sandbox.Apps;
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
    [property: Id(8)] bool AutoUpdates = true)
{
    public GeneralSettingsState() : this("Owner", "owner", "", true, "ino", null, true, "en-US", true) { }
}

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

[GrainType("settings.general")]
internal sealed class GeneralSettingsScreen(
    [PersistentState("settings-general", "brain-state")] IPersistentState<GeneralSettingsState> state)
    : Screen<GeneralSettingsState>(state), IGeneralSettingsScreen
{
    private static readonly ComboBoxOption[] Languages =
    [
        new("en-US", "English — US"),
        new("uk-UA", "Ukrainian"),
        new("de-DE", "Deutsch"),
        new("ja-JP", "Japanese"),
    ];

    protected override View Render(GeneralSettingsState s) => new("General",
        Ui.VStack(
            Space.Lg,
            Ui.Heading("General", 2, "Language, startup preferences, and owner profile."),
            Ui.Panel(
                key: "panel:startup",
                title: "System & Startup",
                child: Ui.VStack(
                    Space.Sm,
                    Ui.SettingRow(
                        key: "row:launch-startup",
                        title: "Launch IntoChat OS on Startup",
                        description: "Starts background Kernel and system tray companion automatically.",
                        control: Ui.Toggle("toggle:launch-startup", "Launch on Startup", s.LaunchOnStartup, new SetLaunchOnStartupSignal(!s.LaunchOnStartup))),
                    Ui.SettingRow(
                        key: "row:display-language",
                        title: "Display Language (English — US)",
                        description: "Applies to Chat, Settings, and all built-in software.",
                        control: Ui.Select("select:language", "Language", s.Language, Languages, new SetDisplayLanguageSignal())),
                    Ui.SettingRow(
                        key: "row:auto-updates",
                        title: "Automatic Updates (Stable Channel)",
                        description: "Downloads signed IntoChat OS updates in the background.",
                        control: Ui.Toggle("toggle:auto-updates", "Auto Updates", s.AutoUpdates, new SetAutoUpdatesSignal(!s.AutoUpdates))))),
            Ui.Panel(
                key: "panel:profile",
                title: "Owner Profile",
                child: Ui.VStack(
                    Space.Md,
                    Ui.TextBox(key: "textbox:display-name", label: "Display Name", onSubmit: new SetGeneralDisplayName(), value: s.DisplayName, placeholder: "Your name"),
                    Ui.TextBox(key: "textbox:handle", label: "Handle", onSubmit: new SetGeneralHandle(), value: s.Handle, placeholder: "owner"),
                    Ui.TextBox(key: "textbox:bio", label: "Bio", onSubmit: new SetGeneralBio(), kind: TextBoxKind.Multiline, value: s.Bio, placeholder: "Short bio"))),
            s.Status is { Length: > 0 } status ? Ui.StatusPill(StatusKind.Done, status) : null));

    [On]
    public async Task On(SetGeneralDisplayName msg)
    {
        var name = msg.Value.Trim();
        if (name.Length == 0) { return; }
        await TryUpdateSettingsAsync(s => s.Patch(new PreferencesPatch(DisplayName: name)));
        await Show(State with { DisplayName = name, Status = "Display name updated." });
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
    public Task On(SetAutoUpdatesSignal msg)
        => Show(State with { AutoUpdates = msg.Enabled, Status = msg.Enabled ? "Automatic updates enabled." : "Automatic updates paused." });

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
