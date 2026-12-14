using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// The one resolver over <see cref="IUserSettings"/>. Brain appearance lives in <c>os.settings</c>;
/// the device layer only holds genuinely device-specific values and is not part of this aggregate.
/// </summary>
[Neuron("os.appearance"), StatelessNeuron]
internal sealed class AppearanceSettingsNeuron : DigitalBrain.Neurons.Neuron, IAppearanceSettings
{
    public async Task<AppearanceSettings> Read(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return AppearanceSettingsMapping.From(await UserSettings().Read());
    }

    public async Task Apply(AppearanceSettings next, AppearanceLayer layer = AppearanceLayer.Brain, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (layer == AppearanceLayer.Device)
        {
            throw new InvalidOperationException(
                "The typed appearance aggregate has no device-layer values; write device density or motion through the device preference store.");
        }

        cancellationToken.ThrowIfCancellationRequested();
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
