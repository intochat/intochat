using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Sdk.Settings;
using IntoChat.Software.Settings.Internal.Settings.Sections.Ai;
using IntoChat.Software.Settings.Internal.Settings.Sections.Appearance;
using IntoChat.Software.Settings.Internal.Settings.Sections.Apps;
using IntoChat.Software.Settings.Internal.Settings.Sections.Connections;
using IntoChat.Software.Settings.Internal.Settings.Sections.Devices;
using IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

namespace IntoChat.Software.Settings.Internal.Settings;

internal sealed class BrainPreferenceStore(IUserSettings userSettings)
{
    private readonly IUserSettings _userSettings = userSettings ?? throw new ArgumentNullException(nameof(userSettings));

    public Task<UserSettingsState> LoadAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return _userSettings.Read();
    }

    public async Task<bool> ApplyAppearanceAsync(
        IAppearanceSettings? appearance, string key, string value, CancellationToken cancellationToken = default)
    {
        _ = appearance;
        _ = cancellationToken;
        AppearancePatch? patch = key switch
        {
            "accent" => new AppearancePatch(Accent: value),
            "density" => new AppearancePatch(Density: value),
            "radius" => new AppearancePatch(Radius: value),
            "motion" => new AppearancePatch(Motion: value),
            _ => null,
        };
        if (patch is null) { return false; }
        await _userSettings.Patch(new PreferencesPatch(Appearance: patch));
        return true;
    }

    public async Task<UserSettingsState> SaveAsync(SettingsSavePreferences request, GeneralAppearanceState current, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(current);

        var requestedMode = request.ThemeMode ?? (request.Theme is "light" or "dark" ? request.Theme : null);
        var appearancePatch = requestedMode is not null || !string.IsNullOrWhiteSpace(request.StylePreset) || !string.IsNullOrWhiteSpace(request.DesktopTone)
            ? new AppearancePatch(
                Mode: requestedMode is not null ? AppearanceSettingsMapping.Mode(requestedMode) : null,
                Preset: !string.IsNullOrWhiteSpace(request.StylePreset) ? AppearanceSettingsMapping.Preset(request.StylePreset) : null,
                Tone: !string.IsNullOrWhiteSpace(request.DesktopTone) ? AppearanceSettingsMapping.Tone(request.DesktopTone) : null)
            : null;
        var desktopPatch = !string.IsNullOrWhiteSpace(request.BarLayout) ? new DesktopShellPatch(BarLayout: request.BarLayout) : null;
        var localePatch = !string.IsNullOrWhiteSpace(request.Language) || !string.IsNullOrWhiteSpace(request.TimeZone) || !string.IsNullOrWhiteSpace(request.DateFormat)
            ? new LocalizationPatch(Language: request.Language, TimeZone: request.TimeZone, DateFormat: request.DateFormat)
            : null;

        return await _userSettings.Patch(new PreferencesPatch(
            DisplayName: request.DisplayName,
            DefaultModel: request.DefaultModel,
            Appearance: appearancePatch,
            Desktop: desktopPatch,
            Locale: localePatch));
    }
}