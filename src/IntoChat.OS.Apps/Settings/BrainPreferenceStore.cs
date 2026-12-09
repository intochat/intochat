using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Settings;

/// <summary>
/// Persists and loads user preferences cleanly through the underlying <see cref="IUserSettings"/> store.
/// It is also the one writer of the appearance extras through <see cref="IAppearanceSettings"/>.
/// </summary>
public sealed class BrainPreferenceStore(IUserSettings userSettings)
{
    private readonly IUserSettings _userSettings = userSettings ?? throw new ArgumentNullException(nameof(userSettings));

    public Task<UserSettingsState> LoadAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        return _userSettings.Read();
    }

    /// <summary>Writes one visual extra into the one appearance aggregate; false for a key that is not an appearance value.</summary>
    public async Task<bool> ApplyAppearanceAsync(
        IAppearanceSettings? appearance,
        string key,
        string value,
        CancellationToken cancellationToken = default)
    {
        var storageKey = key switch
        {
            "accent" => AppearanceSettingsKeys.Accent,
            "density" => AppearanceSettingsKeys.Density,
            "radius" => AppearanceSettingsKeys.Radius,
            "motion" => AppearanceSettingsKeys.Motion,
            _ => null,
        };
        if (storageKey is null) { return false; }

        if (appearance is not null)
        {
            var current = await appearance.Read(cancellationToken);
            var next = key switch
            {
                "accent" => current with { Accent = value },
                "density" => current with { Density = value },
                "radius" => current with { Radius = value },
                _ => current with { Motion = value },
            };
            await appearance.Apply(next, cancellationToken: cancellationToken);
            return true;
        }

        await _userSettings.SetVariable(storageKey, value);
        return true;
    }

    public async Task<UserSettingsState> SaveAsync(SettingsSavePreferences request, GeneralAppearanceState current, CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(current);

        var requestedMode = request.ThemeMode
            ?? (request.Theme is "light" or "dark" ? request.Theme : null)
            ?? current.ThemeMode;
        var updated = await _userSettings.SetProfile(
            request.DisplayName ?? current.DisplayName,
            requestedMode,
            request.DefaultModel ?? string.Empty);

        if (!string.IsNullOrWhiteSpace(request.StylePreset) || !string.IsNullOrWhiteSpace(request.BarLayout))
        {
            updated = await _userSettings.SetUiIdentity(
                request.StylePreset ?? current.StylePreset,
                request.BarLayout ?? current.BarLayout);
        }

        if (new[] { request.ThemeMode, request.DesktopTone, request.Language, request.TimeZone, request.DateFormat }.Any(v => !string.IsNullOrWhiteSpace(v)))
        {
            updated = await _userSettings.SetPreferences(
                request.ThemeMode ?? current.ThemeMode,
                request.DesktopTone ?? current.DesktopTone,
                request.Language ?? current.Language,
                request.TimeZone ?? current.TimeZone,
                request.DateFormat ?? current.DateFormat);
        }

        return updated;
    }
}
