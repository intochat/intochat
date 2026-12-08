/*
# GeneralSettingsDomain
Bounded General, Desktop & Dock, and Danger Zone domain slice of System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Social;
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
    bool ConfirmingInoStop = false,
    string Handle = "user",
    string Bio = "",
    string AvatarUrl = "",
    string AccountId = "",
    string BrainId = "",
    int FriendCount = 0,
    int PostCount = 0)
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

public sealed class GeneralSettingsDomain(BrainPreferenceStore? preferenceStore = null)
{
    public async Task<GeneralAppearanceState> HydrateAsync(SettingsTurn turn, GeneralAppearanceState current, string section, UserSettingsState? user)
    {
        var next = user is not null ? current.HydrateFrom(user, section: section) : current with { Section = section };
        if (string.Equals(section, "profile", StringComparison.OrdinalIgnoreCase))
        {
            next = await HydrateProfileDetailsAsync(turn, next);
        }
        return next with { InoStopped = InoStopStatus.Of(await TryReadPostureAsync(turn)), ConfirmingInoStop = false };
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SavePersonalProfileAsync(
        SettingsTurn turn,
        SettingsAppState state,
        string? displayName,
        string? handle,
        string? bio,
        string? avatarUrl)
    {
        var cleanDisplayName = string.IsNullOrWhiteSpace(displayName) ? state.General.DisplayName : displayName.Trim();
        if (Decision.Check("save-personal-profile", SettingsRules.ValidDisplayNameRule(cleanDisplayName)) is { } rejected)
        {
            return (state, SettingsActionResult.Refused(rejected.Rejection!));
        }

        var rawHandle = (handle ?? state.General.Handle ?? string.Empty).Trim().TrimStart('@');
        var cleanHandle = string.IsNullOrWhiteSpace(rawHandle) ? "user" : rawHandle;
        var cleanBio = (bio ?? string.Empty).Trim();
        var cleanAvatar = (avatarUrl ?? string.Empty).Trim();

        string[] existingPinned = [];
        if (turn.OptionalNeuron<IProfile>("profile") is { } profile)
        {
            try
            {
                var currentProfile = await profile.Read();
                existingPinned = currentProfile.PinnedApps ?? [];
                await profile.UpdateProfile(cleanHandle, cleanDisplayName, cleanBio, existingPinned, cleanAvatar);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogDebug(ex, "IProfile update skipped during SavePersonalProfileAsync.");
            }
        }

        var store = preferenceStore ?? new BrainPreferenceStore(turn.UserSettings);
        var updatedSettings = await store.SaveAsync(new SettingsSavePreferences(DisplayName: cleanDisplayName), state.General);
        var hydrated = await HydrateAsync(turn, state.General.HydrateFrom(updatedSettings, section: "profile"), "profile", updatedSettings);
        hydrated = hydrated with
        {
            DisplayName = cleanDisplayName,
            Handle = cleanHandle,
            Bio = cleanBio,
            AvatarUrl = cleanAvatar,
        };
        return (
            state with { General = hydrated },
            new SettingsActionResult($"Saved profile: {cleanDisplayName} (@{cleanHandle})"));
    }

    private static async Task<GeneralAppearanceState> HydrateProfileDetailsAsync(SettingsTurn turn, GeneralAppearanceState basis)
    {
        var accountId = turn.Caller?.For?.Account ?? turn.BrainId?.Value ?? string.Empty;
        var brainId = turn.BrainId?.Value ?? string.Empty;
        var handle = basis.Handle;
        var displayName = basis.DisplayName;
        var bio = basis.Bio;
        var avatarUrl = basis.AvatarUrl;
        var friendCount = 0;
        var postCount = 0;

        if (turn.OptionalNeuron<IProfile>("profile") is { } profile)
        {
            try
            {
                var p = await profile.Read();
                if (!string.IsNullOrWhiteSpace(p.Handle)) { handle = p.Handle.Trim().TrimStart('@'); }
                if (!string.IsNullOrWhiteSpace(p.DisplayName) && !string.Equals(p.DisplayName, "User", StringComparison.Ordinal))
                {
                    displayName = p.DisplayName.Trim();
                }
                bio = p.Bio ?? string.Empty;
                avatarUrl = p.AvatarUrl ?? string.Empty;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogDebug(ex, "Optional IProfile read skipped during profile section hydration.");
            }
        }

        if (turn.OptionalNeuron<IFriends>("friends") is { } friends)
        {
            try
            {
                friendCount = (await friends.List()).Length;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogDebug(ex, "Optional IFriends count skipped during profile section hydration.");
            }
        }

        if (turn.OptionalSingleton<IPosts>() is { } posts)
        {
            try
            {
                postCount = (await posts.Since(0)).Posts.Length;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogDebug(ex, "Optional IPosts count skipped during profile section hydration.");
            }
        }

        return basis with
        {
            DisplayName = displayName,
            Handle = handle,
            Bio = bio,
            AvatarUrl = avatarUrl,
            AccountId = accountId,
            BrainId = brainId,
            FriendCount = friendCount,
            PostCount = postCount,
        };
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ReloadPreferencesAsync(SettingsTurn turn, SettingsAppState state)
    {
        var general = await HydrateAsync(turn, state.General, state.General.Section, await turn.TryReadUserSettingsAsync());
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

        var current = await turn.TryReadUserSettingsAsync() is { } stored ? state.General.HydrateFrom(stored, section: state.General.Section) : state.General;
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

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ExportBrainAsync(SettingsTurn turn, SettingsAppState state)
    {
        var brainId = turn.BrainId?.Value ?? string.Empty;
        var snapshot = await PortableBrainArchive.ExportAsync(
            brainId, turn.UserSettings, RequireProfile(turn), turn.OptionalNeuron<IBehaviorHost>(IBehaviorHost.DefaultKey), turn.OptionalSingleton<IPosts>());
        var json = PortableBrainArchive.ToJson(snapshot);
        return (
            state with { General = state.General with { ExportedArchiveJson = json } },
            new SettingsActionResult($"Exported portable brain archive ({snapshot.Units.Count} unit(s)).", NavigateSection: "danger", NavigateSheet: "export-archive"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ImportBrainAsync(
        SettingsTurn turn, SettingsAppState state, SettingsImportBrain request)
    {
        if (Decision.Check("import-brain", SettingsRules.HasPortableArchiveRule(request.ArchiveJson, state.General.ExportedArchiveJson)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var archiveJson = string.IsNullOrWhiteSpace(request.ArchiveJson) ? state.General.ExportedArchiveJson! : request.ArchiveJson;
        var snapshot = PortableBrainArchive.FromJson(archiveJson);
        await PortableBrainArchive.ImportAsync(
            snapshot, turn.UserSettings, RequireProfile(turn), turn.OptionalNeuron<IBehaviorHost>(IBehaviorHost.DefaultKey), turn.OptionalSingleton<IPosts>());
        var user = await turn.UserSettings.Read();
        return (
            state with { General = state.General.HydrateFrom(user, archiveJson: archiveJson) },
            new SettingsActionResult($"Restored portable brain archive from {snapshot.BrainId} ({snapshot.Units.Count} unit(s)).", NavigateSection: "danger"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> StopInoAsync(
        SettingsTurn turn, SettingsAppState state, SettingsStopIno request)
    {
        if (!request.Confirmed)
        {
            var armed = state with { General = state.General with { ConfirmingInoStop = true, CancelInoFlows = request.CancelFlows } };
            return (armed, new SettingsActionResult("Confirm to stop Ino.", NavigateSection: "danger"));
        }

        var posture = RequirePosture(turn);
        string[] tags = request.CancelFlows ? [ContextTags.Interrupt, SecurityPosture.CancelFlowsTag] : [ContextTags.Interrupt];
        try { await posture.Set(new ContextEntry(SecurityPosture.StopEntry, InoStopStatus.Text, [], tags)); }
        catch (RuleViolationException refused)
        {
            return (state with { General = state.General with { ConfirmingInoStop = false } }, SettingsActionResult.Refused(refused.Rejected));
        }

        var stopped = InoStopStatus.Of(await posture.Read());
        var next = state with { General = state.General with { InoStopped = stopped, ConfirmingInoStop = false, CancelInoFlows = false } };
        return (next, new SettingsActionResult(
            request.CancelFlows ? "Ino is stopped, and its running flows were cancelled." : "Ino is stopped.", NavigateSection: "danger"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ResumeInoAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (turn.OptionalNeuron<IAgentContext>(SecurityPosture.Key) is not { } posture)
        {
            return (state, new SettingsActionResult("Ino is not stopped.", NavigateSection: "danger"));
        }

        try { await posture.Remove(SecurityPosture.StopEntry); }
        catch (RuleViolationException refused) { return (state, SettingsActionResult.Refused(refused.Rejected)); }

        var stopped = InoStopStatus.Of(await posture.Read());
        return (
            state with { General = state.General with { InoStopped = stopped } },
            new SettingsActionResult("Ino is running again. Flows cancelled by the stop stay cancelled.", NavigateSection: "danger"));
    }

    public async Task<SettingsAppState?> HandleToggledAsync(SettingsTurn turn, SettingsAppState state, string key, bool isOn)
    {
        if (string.Equals(key, SettingsWorkspaceAndSystemView.CancelInoFlowsKey, StringComparison.Ordinal))
        {
            return state with { General = state.General with { CancelInoFlows = isOn } };
        }

        var nextGeneral = state.General.ApplyBarToggle(key, isOn);
        if (nextGeneral == state.General) { return null; }
        await turn.TrySetToggleVariableAsync(key, isOn);
        return state with { General = nextGeneral };
    }

    public static SettingsSavePreferences? BuildSelectionSave(GeneralAppearanceState general, string? key, string selectedId) => key switch
    {
        SettingsControls.ThemeMode when selectedId != general.ThemeMode
            => new SettingsSavePreferences(Theme: selectedId is "light" or "dark" ? selectedId : null, ThemeMode: selectedId),
        SettingsControls.BarLayout when selectedId != general.BarLayout
            => new SettingsSavePreferences(BarLayout: selectedId),
        _ => null,
    };

    private static IProfile RequireProfile(SettingsTurn turn)
        => turn.OptionalNeuron<IProfile>("profile")
            ?? throw new InvalidOperationException("The profile is unavailable, so the brain archive cannot be exported or restored.");

    private static IAgentContext RequirePosture(SettingsTurn turn)
        => turn.OptionalNeuron<IAgentContext>(SecurityPosture.Key)
            ?? throw new InvalidOperationException("The security posture is unavailable, so Ino cannot be stopped or resumed here.");

    private static async Task<ContextSnapshot?> TryReadPostureAsync(SettingsTurn turn)
    {
        if (turn.OptionalNeuron<IAgentContext>(SecurityPosture.Key) is not { } posture) { return null; }
        try { return await posture.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "The security posture is unavailable during detached preview."); return null; }
    }
}
