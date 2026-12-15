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
