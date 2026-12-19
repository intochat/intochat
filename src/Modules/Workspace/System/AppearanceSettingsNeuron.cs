using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps;

[Neuron("os.appearance"), StatelessNeuron]
internal sealed class AppearanceSettingsNeuron(IDevicePreferenceStore? devicePreferences = null)
    : Neuron, IAppearanceSettings
{
    private const string DesktopToneDeviceKey = "ui.desktop-tone";

    public async Task<AppearanceSettings> Read(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resolved = AppearanceSettingsMapping.From(await UserSettings().Read());
        if (devicePreferences is null) { return resolved; }

        var deviceValues = await devicePreferences.ReadAllAsync(cancellationToken);
        if (deviceValues.Count == 0) { return resolved; }

        return resolved with
        {
            Density = ReadNonEmpty(deviceValues, AppearanceSettingsKeys.Density) ?? resolved.Density,
            Radius = ReadNonEmpty(deviceValues, AppearanceSettingsKeys.Radius) ?? resolved.Radius,
            Motion = ReadNonEmpty(deviceValues, AppearanceSettingsKeys.Motion) ?? resolved.Motion,
            Tone = ReadNonEmpty(deviceValues, DesktopToneDeviceKey) is { } tone ? AppearanceSettingsMapping.Tone(tone) : resolved.Tone,
        };
    }

    public async Task Apply(AppearanceSettings next, AppearanceLayer layer = AppearanceLayer.Brain, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(next);
        cancellationToken.ThrowIfCancellationRequested();

        if (layer == AppearanceLayer.Device)
        {
            if (devicePreferences is null) { return; }
            await devicePreferences.SetAsync(AppearanceSettingsKeys.Density, next.Density, cancellationToken);
            await devicePreferences.SetAsync(AppearanceSettingsKeys.Radius, next.Radius, cancellationToken);
            await devicePreferences.SetAsync(AppearanceSettingsKeys.Motion, next.Motion, cancellationToken);
            await devicePreferences.SetAsync(DesktopToneDeviceKey, AppearanceSettingsMapping.Id(next.Tone), cancellationToken);
            return;
        }

        await UserSettings().Patch(new PreferencesPatch(
            Appearance: new AppearancePatch(next.Mode, next.Preset, next.Tone, next.Accent, next.Density, next.Radius, next.Motion),
            Locale: new LocalizationPatch(next.Language, next.TimeZone, next.DateFormat)));
    }

    private static string? ReadNonEmpty(IReadOnlyDictionary<string, string> values, string key)
        => values.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val.Trim() : null;

    private IUserSettings UserSettings() => Brain.Get<IUserSettings>(new DigitalBrain.NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey));
}
