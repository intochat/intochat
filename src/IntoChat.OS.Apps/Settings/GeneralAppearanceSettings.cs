/*
# GeneralAppearanceSettings
Sub-screen for profile preferences, theme, regional format, and Ino pause controls under System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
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
    public GeneralAppearanceState()
        : this(DefaultModel: "")
    {
    }

    // An unset model is the catalog's device chat default; the literal lives only in models.json.
    public string DefaultModel { get; init; } = string.IsNullOrEmpty(DefaultModel) ? KnownModels.Defaults.Device[ModelRole.Chat].Value : DefaultModel;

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

/// <summary>The owner's stop on Ino, as the security posture holds it: since when, why, and whether it also cancelled Ino's flows.</summary>
public sealed record InoStopStatus(DateTimeOffset At, string Reason, bool CancelledFlows)
{
    public const string Text = SecurityPosture.StopText;

    // The posture's stop entry when it is a trusted interrupt (the owner's or the platform's); null otherwise.
    public static InoStopStatus? Of(ContextSnapshot? posture)
        => posture?.Entries.FirstOrDefault(static entry => entry.Name == SecurityPosture.StopEntry) is { } entry
            && entry.EffectiveTags.Contains(ContextTags.Interrupt)
            && entry.Provenance is { Trust: ContextTrust.User or ContextTrust.Platform } provenance
            ? new InoStopStatus(provenance.At, entry.Text, entry.EffectiveTags.Contains(SecurityPosture.CancelFlowsTag))
            : null;
}

/// <summary>
/// Bounded-context Settings sub-screen for General (Appearance &amp; Regional Preferences),
/// Desktop &amp; Dock, and the Danger zone with its portable brain archive export/import.
/// Binds directly to <see cref="IUserSettings"/> via <see cref="IBrain"/> (zero mutable grain fields).
/// </summary>
[Neuron("settings.general")]
[DigitalBrain.Access.OwnerSurface]
public sealed class GeneralAppearanceSettings : AggregateScreen<GeneralAppearanceState>
{
    private IUserSettings UserSettings => Brain.Get<IUserSettings>("settings");
    private IProfile? Profile => OptionalNeuron<IProfile>("profile");
    private ISynapseStudio? SynapseStudio => OptionalNeuron<ISynapseStudio>("ino/synapses");
    private IntoChat.OS.Modules.Apps.Social.IPosts? Posts => OptionalSingleton<IntoChat.OS.Modules.Apps.Social.IPosts>();
    // The security posture: Stop Ino writes the owner's interrupt there as the person, and only the owner's is accepted.
    private IAgentContext? Posture => OptionalNeuron<IAgentContext>(SecurityPosture.Key);

    private T? OptionalNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    private T? OptionalSingleton<T>() where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>() : null;
    }

    public BrainPreferenceStore? PreferenceStore { get; }

    public GeneralAppearanceSettings() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public GeneralAppearanceSettings(BrainPreferenceStore? preferenceStore = null)
    {
        PreferenceStore = preferenceStore;
    }

    protected override string Title => State.Section switch
    {
        "desktop" => "Desktop & Dock",
        "danger" => "Danger zone",
        _ => "General",
    };

    private ILogger Log => GetLogger();

    private SettingsChildren ChildBuilders => new(
        Child<IToggleSwitchControl, ToggleSwitchProps>,
        Child<IComboBoxControl, ComboBoxProps>,
        Child<IFormControl, FormProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        foreach (var key in SettingsControls.DesktopToggleKeys) { await FollowChild<IToggleSwitchControl, Toggled>(key); }
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.ThemeMode);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.BarLayout);
        await FollowChild<IFormControl, Submitted>(SettingsControls.Regional);
        await FollowChild<ICheckBoxControl, Toggled>(SettingsWorkspaceAndSystemView.CancelInoFlowsKey);
    }

    [On] public Task OnSync(SettingsSubScreenSync sync) => Sync(sync.Section, sync.SubPage);
    [On] public Task OnReloadPreferences(SettingsReloadPreferences _) => Report(ReloadPreferences());
    [On] public Task OnExportBrain(SettingsExportBrain _) => Report(ExportBrain());
    [On] public Task OnImportBrain(SettingsImportBrain req) => Report(ImportBrain(req));
    [On] public Task OnStopIno(SettingsStopIno req) => Report(StopIno(req));
    [On] public Task OnDismissStopIno(SettingsDismissStopIno _) => Show(State with { ConfirmingInoStop = false });
    [On] public Task OnResumeIno(SettingsResumeIno _) => Report(ResumeIno());
    [On] public Task OnNavigate(SettingsNavigate nav) => Publish(new SettingsSubScreenNavRequested(nav.Section, nav.SubPage, nav.Sheet));

    // Settings hears every action's outcome: it shows the status, or the rejection banner and the Rejected an operation caller reads.
    private async Task Report(Task<SettingsActionResult> action) => await Publish((await action).ToOutcome());

    public async Task<SettingsActionResult> Sync(string section, string? subPage)
    {
        _ = subPage;
        var user = await TryReadUserSettingsAsync();
        var next = user is not null
            ? State.HydrateFrom(user, section: section)
            : State with { Section = section };
        next = next with { InoStopped = InoStopStatus.Of(await TryReadPostureAsync()), ConfirmingInoStop = false };
        await Show(next);
        return new SettingsActionResult($"Settings ({next.DisplayName} · {next.Theme} · {next.DefaultModel})");
    }

    public Task<SettingsActionResult> ReloadPreferences() => Sync(State.Section, null);

    public Task<GeneralAppearanceState> ReadState() => Task.FromResult(State);

    [On]
    public Task OnSavePreferences(SettingsSavePreferences request) => Report(SavePreferences(request));

    public async Task<SettingsActionResult> SavePreferences(SettingsSavePreferences request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (new[]
            {
                request.DisplayName, request.Theme, request.DefaultModel, request.StylePreset, request.BarLayout,
                request.ThemeMode, request.DesktopTone, request.Language, request.TimeZone, request.DateFormat,
            }.All(static v => v is null))
        {
            return new SettingsActionResult("Nothing to save.");
        }

        var check = State.ApplyPreferences(
            request.DisplayName,
            request.Theme,
            request.DefaultModel,
            request.StylePreset,
            request.BarLayout,
            request.ThemeMode,
            request.DesktopTone);
        if (check.IsRefused)
        {
            return SettingsActionResult.Refused(check.Rejection!);
        }

        if (new[]
            {
                request.DisplayName, request.Theme, request.DefaultModel, request.StylePreset, request.BarLayout,
                request.ThemeMode, request.DesktopTone, request.Language, request.TimeZone, request.DateFormat,
            }.All(string.IsNullOrWhiteSpace))
        {
            return new SettingsActionResult("Nothing to save.");
        }

        var store = PreferenceStore ?? new BrainPreferenceStore(UserSettings);
        var updated = await store.SaveAsync(request, State);
        var next = State.HydrateFrom(updated);
        await Show(next);
        return new SettingsActionResult($"Saved: {updated.DisplayName} ({updated.Theme}, {updated.DefaultModel}, {updated.StylePreset}, {updated.BarLayout})");
    }

    public async Task<SettingsActionResult> ExportBrain()
    {
        var brainId = ResolveBrainId(err => Log.LogDebug(err, "Brain id unavailable for export."))?.Value ?? string.Empty;
        var snapshot = await PortableBrainArchive.ExportAsync(brainId, UserSettings, RequireProfile(), RequireSynapseStudio(), Posts);
        var json = PortableBrainArchive.ToJson(snapshot);
        await Show(State with { ExportedArchiveJson = json });
        return new SettingsActionResult(
            $"Exported portable brain archive ({snapshot.Units.Count} unit(s)).",
            NavigateSection: "danger",
            NavigateSheet: "export-archive");
    }

    public async Task<SettingsActionResult> ImportBrain(SettingsImportBrain request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("import-brain", SettingsRules.HasPortableArchiveRule(request.ArchiveJson, State.ExportedArchiveJson)) is { } refused)
        {
            return SettingsActionResult.Refused(refused.Rejection);
        }

        var archiveJson = string.IsNullOrWhiteSpace(request.ArchiveJson) ? State.ExportedArchiveJson! : request.ArchiveJson;
        var snapshot = PortableBrainArchive.FromJson(archiveJson);
        await PortableBrainArchive.ImportAsync(snapshot, UserSettings, RequireProfile(), RequireSynapseStudio(), Posts);
        var user = await UserSettings.Read();
        var next = State.HydrateFrom(user, archiveJson: archiveJson);
        await Show(next);
        return new SettingsActionResult(
            $"Restored portable brain archive from {snapshot.BrainId} ({snapshot.Units.Count} unit(s)).",
            NavigateSection: "danger");
    }

    // Stop Ino, step one arms the confirmation; step two (Confirmed) writes the interrupt. A refusal (not the brain's owner) is
    // the rejection banner, and nothing is written.
    public async Task<SettingsActionResult> StopIno(SettingsStopIno request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Confirmed)
        {
            await Show(State with { ConfirmingInoStop = true, CancelInoFlows = request.CancelFlows });
            return new SettingsActionResult("Confirm to stop Ino.", NavigateSection: "danger");
        }

        var posture = RequirePosture();
        string[] tags = request.CancelFlows ? [ContextTags.Interrupt, SecurityPosture.CancelFlowsTag] : [ContextTags.Interrupt];
        try
        {
            await posture.Set(new ContextEntry(SecurityPosture.StopEntry, InoStopStatus.Text, [], tags));
        }
        catch (RuleViolationException refused)
        {
            await Show(State with { ConfirmingInoStop = false });
            return SettingsActionResult.Refused(refused.Rejected);
        }

        var stopped = InoStopStatus.Of(await posture.Read());
        await Show(State with { InoStopped = stopped, ConfirmingInoStop = false, CancelInoFlows = false });
        return new SettingsActionResult(
            request.CancelFlows ? "Ino is stopped, and its running flows were cancelled." : "Ino is stopped.",
            NavigateSection: "danger");
    }

    public async Task<SettingsActionResult> ResumeIno()
    {
        // A host without the posture holds no stop, so there is nothing to resume.
        if (Posture is not { } posture) { return new SettingsActionResult("Ino is not stopped.", NavigateSection: "danger"); }
        try
        {
            await posture.Remove(SecurityPosture.StopEntry);
        }
        catch (RuleViolationException refused)
        {
            return SettingsActionResult.Refused(refused.Rejected);
        }

        await Show(State with { InoStopped = InoStopStatus.Of(await posture.Read()) });
        return new SettingsActionResult("Ino is running again. Flows cancelled by the stop stay cancelled.", NavigateSection: "danger");
    }

    [On]
    public async Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        var key = SignalChild;
        if (string.Equals(key, SettingsWorkspaceAndSystemView.CancelInoFlowsKey, StringComparison.Ordinal))
        {
            await Show(State with { CancelInoFlows = toggled.IsOn });
            return;
        }

        var next = key switch
        {
            "bar-notifications" when State.ShowOsBarNotifications != toggled.IsOn => State with { ShowOsBarNotifications = toggled.IsOn },
            "bar-compute" when State.ShowOsBarComputeMeter != toggled.IsOn => State with { ShowOsBarComputeMeter = toggled.IsOn },
            "bar-clock" when State.ShowOsBarClock != toggled.IsOn => State with { ShowOsBarClock = toggled.IsOn },
            _ => null,
        };
        if (next is null || string.IsNullOrEmpty(key))
        {
            return;
        }

        try
        {
            await UserSettings.SetVariable($"settings.toggle.{key}", toggled.IsOn ? "true" : "false");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "Skipping desktop toggle persistence in minimal test host.");
        }

        await Show(next);
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        SettingsSavePreferences? save = SignalChild switch
        {
            SettingsControls.ThemeMode when changed.Id != State.ThemeMode
                => new SettingsSavePreferences(Theme: changed.Id is "light" or "dark" ? changed.Id : null, ThemeMode: changed.Id),
            SettingsControls.BarLayout when changed.Id != State.BarLayout
                => new SettingsSavePreferences(BarLayout: changed.Id),
            _ => null,
        };
        return save is null ? Task.CompletedTask : Report(SavePreferences(save));
    }

    [On]
    public Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (!string.Equals(SignalChild, SettingsControls.Regional, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        string? Val(string field) => submitted.Values.TryGetValue(field, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        return Report(SavePreferences(new SettingsSavePreferences(
            DisplayName: Val("displayName"),
            Language: Val("language"),
            TimeZone: Val("timeZone"),
            DateFormat: Val("dateFormat"))));
    }

    protected override Node Render(GeneralAppearanceState state) => state.Section switch
    {
        "desktop" => SettingsGeneralAndDevicesView.RenderDesktopSection(state, ChildBuilders),
        "danger" => SettingsWorkspaceAndSystemView.RenderDangerSection(state, Child<ICheckBoxControl, CheckBoxProps>),
        _ => SettingsGeneralAndDevicesView.RenderGeneralSection(state, ChildBuilders),
    };

    // The archive spans the profile and the deployed units: a host without them cannot export or restore one.
    private IProfile RequireProfile() => Profile ?? throw new InvalidOperationException("The profile is unavailable, so the brain archive cannot be exported or restored.");

    private ISynapseStudio RequireSynapseStudio() => SynapseStudio ?? throw new InvalidOperationException("Synapse Studio is unavailable, so the brain archive cannot be exported or restored.");

    private IAgentContext RequirePosture() => Posture ?? throw new InvalidOperationException("The security posture is unavailable, so Ino cannot be stopped or resumed here.");

    private async Task<ContextSnapshot?> TryReadPostureAsync()
    {
        if (Posture is null) { return null; }
        try
        {
            return await Posture.Read();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "The security posture is unavailable during detached preview.");
            return null;
        }
    }

    private async Task<UserSettingsState?> TryReadUserSettingsAsync()
    {
        try
        {
            return await UserSettings.Read();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "IUserSettings is unavailable during detached preview.");
            return null;
        }
    }
}
