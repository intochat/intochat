using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// The one resolver over <see cref="IUserSettings"/> (Plane 2) and <see cref="IDevicePreferenceStore"/> (Plane 3).
/// Brain-scoped appearance lives in <c>os.settings</c>; device-scoped appearance (density, motion, radius, tone)
/// routes cleanly through <see cref="IDevicePreferenceStore"/>.
/// </summary>
[Neuron("os.appearance"), StatelessNeuron]
internal sealed class AppearanceSettingsNeuron(IDevicePreferenceStore? devicePreferences = null)
    : DigitalBrain.Neurons.Neuron, IAppearanceSettings
{
    private const string DesktopToneDeviceKey = "ui.desktop-tone";

    public async Task<AppearanceSettings> Read(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resolved = AppearanceSettingsMapping.From(await UserSettings().Read());
        if (devicePreferences is null)
        {
            return resolved;
        }

        var deviceValues = await devicePreferences.ReadAllAsync(cancellationToken);
        if (deviceValues.Count == 0)
        {
            return resolved;
        }

        return resolved with
        {
            Density = deviceValues.TryGetValue(AppearanceSettingsKeys.Density, out var density) && !string.IsNullOrWhiteSpace(density)
                ? density.Trim()
                : resolved.Density,
            Radius = deviceValues.TryGetValue(AppearanceSettingsKeys.Radius, out var radius) && !string.IsNullOrWhiteSpace(radius)
                ? radius.Trim()
                : resolved.Radius,
            Motion = deviceValues.TryGetValue(AppearanceSettingsKeys.Motion, out var motion) && !string.IsNullOrWhiteSpace(motion)
                ? motion.Trim()
                : resolved.Motion,
            Tone = deviceValues.TryGetValue(DesktopToneDeviceKey, out var tone) && !string.IsNullOrWhiteSpace(tone)
                ? AppearanceSettingsMapping.Tone(tone)
                : resolved.Tone,
        };
    }

    public async Task Apply(AppearanceSettings next, AppearanceLayer layer = AppearanceLayer.Brain, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(next);
        cancellationToken.ThrowIfCancellationRequested();

        if (layer == AppearanceLayer.Device)
        {
            if (devicePreferences is null)
            {
                return;
            }

            await devicePreferences.SetAsync(AppearanceSettingsKeys.Density, next.Density, cancellationToken);
            await devicePreferences.SetAsync(AppearanceSettingsKeys.Radius, next.Radius, cancellationToken);
            await devicePreferences.SetAsync(AppearanceSettingsKeys.Motion, next.Motion, cancellationToken);
            await devicePreferences.SetAsync(DesktopToneDeviceKey, AppearanceSettingsMapping.Id(next.Tone), cancellationToken);
            return;
        }

        await UserSettings().Patch(new PreferencesPatch(
            Appearance: new AppearancePatch(
                Mode: next.Mode,
                Preset: next.Preset,
                Tone: next.Tone,
                Accent: next.Accent,
                Density: next.Density,
                Radius: next.Radius,
                Motion: next.Motion),
            Locale: new LocalizationPatch(
                Language: next.Language,
                TimeZone: next.TimeZone,
                DateFormat: next.DateFormat)));
    }

    private IUserSettings UserSettings() => Brain.Get<IUserSettings>(new DigitalBrain.NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey));
}
