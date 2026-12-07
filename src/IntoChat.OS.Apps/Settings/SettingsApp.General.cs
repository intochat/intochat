/*
# SettingsApp.General
Bounded General, Desktop & Dock, and Danger Zone slice of System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

public sealed record GeneralAppearanceState(
    string Section = "general",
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
    bool ConfirmingInoStop = false)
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
    public GeneralAppearanceState HydrateFrom(UserSettingsState user, string? section = null, string? archiveJson = null)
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

        return this with
        {
            Section = string.IsNullOrWhiteSpace(section) ? Section : section,
            DisplayName = cleanName,
            Theme = cleanTheme,
            DefaultModel = string.IsNullOrWhiteSpace(user.DefaultModel) ? DefaultModel : user.DefaultModel.Trim(),
            StylePreset = string.IsNullOrWhiteSpace(user.StylePreset) ? StylePreset : user.StylePreset,
            BarLayout = string.IsNullOrWhiteSpace(user.BarLayout) ? BarLayout : user.BarLayout,
            ThemeMode = cleanMode,
            DesktopTone = string.IsNullOrWhiteSpace(user.DesktopTone) ? DesktopTone : user.DesktopTone,
            Language = string.IsNullOrWhiteSpace(user.Language) ? Language : user.Language,
            TimeZone = string.IsNullOrWhiteSpace(user.TimeZone) ? TimeZone : user.TimeZone,
            DateFormat = string.IsNullOrWhiteSpace(user.DateFormat) ? DateFormat : user.DateFormat,
            ShowOsBarNotifications = SettingsRules.ResolveStoredBool(vars, "settings.toggle.bar-notifications", ShowOsBarNotifications),
            ShowOsBarComputeMeter = SettingsRules.ResolveStoredBool(vars, "settings.toggle.bar-compute", ShowOsBarComputeMeter),
            ShowOsBarClock = SettingsRules.ResolveStoredBool(vars, "settings.toggle.bar-clock", ShowOsBarClock),
            ExportedArchiveJson = archiveJson ?? ExportedArchiveJson,
            Variables = vars,
        };
    }
}

public sealed record InoStopStatus(DateTimeOffset At, string Reason, bool CancelledFlows)
{
    public const string Text = SecurityPosture.StopText;

    public static InoStopStatus? Of(ContextSnapshot? posture)
        => posture?.Entries.FirstOrDefault(static entry => entry.Name == SecurityPosture.StopEntry) is { } entry
            && entry.EffectiveTags.Contains(ContextTags.Interrupt)
            && entry.Provenance is { Trust: ContextTrust.User or ContextTrust.Platform } provenance
            ? new InoStopStatus(provenance.At, entry.Text, entry.EffectiveTags.Contains(SecurityPosture.CancelFlowsTag))
            : null;
}

public sealed partial class SettingsApp
{
    private IProfile? Profile => OptionalNeuron<IProfile>("profile");
    private IBehaviorHost? BehaviorHost => OptionalNeuron<IBehaviorHost>(IBehaviorHost.DefaultKey);
    private IntoChat.OS.Modules.Apps.Social.IPosts? Posts => OptionalSingleton<IntoChat.OS.Modules.Apps.Social.IPosts>();
    private IAgentContext? Posture => OptionalNeuron<IAgentContext>(SecurityPosture.Key);

    private Node RenderGeneralSlice(GeneralAppearanceState state) => state.Section switch
    {
        "desktop" => SettingsGeneralAndDevicesView.RenderDesktopSection(state, ChildBuilders),
        "danger" => SettingsWorkspaceAndSystemView.RenderDangerSection(state, Child<ICheckBoxControl, CheckBoxProps>),
        _ => SettingsGeneralAndDevicesView.RenderGeneralSection(state, ChildBuilders),
    };

    private async Task<GeneralAppearanceState> HydrateGeneralSliceAsync(GeneralAppearanceState current, string section, UserSettingsState? user)
    {
        var next = user is not null ? current.HydrateFrom(user, section: section) : current with { Section = section };
        return next with { InoStopped = InoStopStatus.Of(await TryReadPostureAsync()), ConfirmingInoStop = false };
    }

    [On]
    public async Task ReloadPreferences(SettingsReloadPreferences _)
    {
        var general = await HydrateGeneralSliceAsync(State.General, State.General.Section, await TryReadUserSettingsAsync());
        await ApplyOutcomeAsync(State with { General = general }, new SettingsActionResult($"Settings ({general.DisplayName} · {general.Theme} · {general.DefaultModel})"));
    }

    [On]
    public async Task SavePreferences(SettingsSavePreferences request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string?[] fields =
        [
            request.DisplayName, request.Theme, request.DefaultModel, request.StylePreset, request.BarLayout,
            request.ThemeMode, request.DesktopTone, request.Language, request.TimeZone, request.DateFormat,
        ];
        if (fields.All(static v => v is null)) { await ApplyOutcomeAsync(State, new SettingsActionResult("Nothing to save.")); return; }

        var current = await TryReadUserSettingsAsync() is { } stored ? State.General.HydrateFrom(stored, section: State.General.Section) : State.General;
        var check = current.ApplyPreferences(
            request.DisplayName, request.Theme, request.DefaultModel, request.StylePreset, request.BarLayout, request.ThemeMode, request.DesktopTone);
        if (check.IsRefused) { await RejectAsync(State with { General = current }, check.Rejection!); return; }
        if (fields.All(string.IsNullOrWhiteSpace)) { await ApplyOutcomeAsync(State with { General = current }, new SettingsActionResult("Nothing to save.")); return; }

        var store = Service<BrainPreferenceStore>() is { } injected ? injected : new BrainPreferenceStore(UserSettings);
        var updated = await store.SaveAsync(request, current);
        await ApplyOutcomeAsync(
            State with { General = current.HydrateFrom(updated) },
            new SettingsActionResult($"Saved: {updated.DisplayName} ({updated.Theme}, {updated.DefaultModel}, {updated.StylePreset}, {updated.BarLayout})"));
    }

    [On]
    public async Task ExportBrain(SettingsExportBrain _)
    {
        var (next, outcome) = await ExportBrainCoreAsync();
        await ApplyOutcomeAsync(next, outcome);
    }

    [On]
    public async Task ImportBrain(SettingsImportBrain request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (next, outcome) = await ImportBrainCoreAsync(request);
        await ApplyOutcomeAsync(next, outcome);
    }

    [On]
    public async Task StopIno(SettingsStopIno request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (next, outcome) = await StopInoCoreAsync(request);
        await ApplyOutcomeAsync(next, outcome);
    }

    [On] public Task DismissStopIno(SettingsDismissStopIno _) => UpdateAsync(State with { General = State.General with { ConfirmingInoStop = false } });

    [On]
    public async Task ResumeIno(SettingsResumeIno _)
    {
        if (Posture is not { } posture) { await ApplyOutcomeAsync(State, new SettingsActionResult("Ino is not stopped.", NavigateSection: "danger")); return; }
        try { await posture.Remove(SecurityPosture.StopEntry); }
        catch (RuleViolationException refused) { await RejectAsync(refused.Rejected); return; }

        var stopped = InoStopStatus.Of(await posture.Read());
        await ApplyOutcomeAsync(
            State with { General = State.General with { InoStopped = stopped } },
            new SettingsActionResult("Ino is running again. Flows cancelled by the stop stay cancelled.", NavigateSection: "danger"));
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ExportBrainCoreAsync()
    {
        var brainId = TryBrainOrNull()?.Value ?? string.Empty;
        var snapshot = await PortableBrainArchive.ExportAsync(brainId, UserSettings, RequireProfile(), BehaviorHost, Posts);
        var json = PortableBrainArchive.ToJson(snapshot);
        return (
            State with { General = State.General with { ExportedArchiveJson = json } },
            new SettingsActionResult($"Exported portable brain archive ({snapshot.Units.Count} unit(s)).", NavigateSection: "danger", NavigateSheet: "export-archive"));
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ImportBrainCoreAsync(SettingsImportBrain request)
    {
        if (Decision.Check("import-brain", SettingsRules.HasPortableArchiveRule(request.ArchiveJson, State.General.ExportedArchiveJson)) is { } refused)
        {
            return (State, SettingsActionResult.Refused(refused.Rejection));
        }

        var archiveJson = string.IsNullOrWhiteSpace(request.ArchiveJson) ? State.General.ExportedArchiveJson! : request.ArchiveJson;
        var snapshot = PortableBrainArchive.FromJson(archiveJson);
        await PortableBrainArchive.ImportAsync(snapshot, UserSettings, RequireProfile(), BehaviorHost, Posts);
        var user = await UserSettings.Read();
        return (
            State with { General = State.General.HydrateFrom(user, archiveJson: archiveJson) },
            new SettingsActionResult($"Restored portable brain archive from {snapshot.BrainId} ({snapshot.Units.Count} unit(s)).", NavigateSection: "danger"));
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> StopInoCoreAsync(SettingsStopIno request)
    {
        if (!request.Confirmed)
        {
            var armed = State with { General = State.General with { ConfirmingInoStop = true, CancelInoFlows = request.CancelFlows } };
            return (armed, new SettingsActionResult("Confirm to stop Ino.", NavigateSection: "danger"));
        }

        var posture = RequirePosture();
        string[] tags = request.CancelFlows ? [ContextTags.Interrupt, SecurityPosture.CancelFlowsTag] : [ContextTags.Interrupt];
        try { await posture.Set(new ContextEntry(SecurityPosture.StopEntry, InoStopStatus.Text, [], tags)); }
        catch (RuleViolationException refused)
        {
            return (State with { General = State.General with { ConfirmingInoStop = false } }, SettingsActionResult.Refused(refused.Rejected));
        }

        var stopped = InoStopStatus.Of(await posture.Read());
        var next = State with { General = State.General with { InoStopped = stopped, ConfirmingInoStop = false, CancelInoFlows = false } };
        return (next, new SettingsActionResult(
            request.CancelFlows ? "Ino is stopped, and its running flows were cancelled." : "Ino is stopped.", NavigateSection: "danger"));
    }

    private async Task HandleGeneralToggledAsync(string key, bool isOn)
    {
        if (string.Equals(key, SettingsWorkspaceAndSystemView.CancelInoFlowsKey, StringComparison.Ordinal))
        {
            await Show(State with { General = State.General with { CancelInoFlows = isOn } });
            return;
        }

        var general = State.General;
        var nextGeneral = key switch
        {
            "bar-notifications" when general.ShowOsBarNotifications != isOn => general with { ShowOsBarNotifications = isOn },
            "bar-compute" when general.ShowOsBarComputeMeter != isOn => general with { ShowOsBarComputeMeter = isOn },
            "bar-clock" when general.ShowOsBarClock != isOn => general with { ShowOsBarClock = isOn },
            _ => null,
        };
        if (nextGeneral is null) { return; }
        await TrySetToggleVariableAsync(key, isOn);
        await Show(State with { General = nextGeneral });
    }

    private Task HandleGeneralSelectionChangedAsync(string? key, string selectedId)
    {
        SettingsSavePreferences? save = key switch
        {
            SettingsControls.ThemeMode when selectedId != State.General.ThemeMode
                => new SettingsSavePreferences(Theme: selectedId is "light" or "dark" ? selectedId : null, ThemeMode: selectedId),
            SettingsControls.BarLayout when selectedId != State.General.BarLayout
                => new SettingsSavePreferences(BarLayout: selectedId),
            _ => null,
        };
        return save is null ? Task.CompletedTask : SavePreferences(save);
    }

    private IProfile RequireProfile() => Profile ?? throw new InvalidOperationException("The profile is unavailable, so the brain archive cannot be exported or restored.");

    private IAgentContext RequirePosture() => Posture ?? throw new InvalidOperationException("The security posture is unavailable, so Ino cannot be stopped or resumed here.");

    private async Task<ContextSnapshot?> TryReadPostureAsync()
    {
        if (Posture is null) { return null; }
        try { return await Posture.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "The security posture is unavailable during detached preview."); return null; }
    }
}
