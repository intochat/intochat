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
        var userSettings = UserSettings();
        var current = await userSettings.Read();
        await userSettings.SetPreferences(
            AppearanceSettingsMapping.Id(next.Mode),
            AppearanceSettingsMapping.Id(next.Tone),
            next.Language,
            next.TimeZone,
            next.DateFormat);
        await userSettings.SetUiIdentity(AppearanceSettingsMapping.Id(next.Preset), current.BarLayout);
        await userSettings.SetVariable(AppearanceSettingsKeys.Accent, next.Accent);
        await userSettings.SetVariable(AppearanceSettingsKeys.Density, next.Density);
        await userSettings.SetVariable(AppearanceSettingsKeys.Radius, next.Radius);
        await userSettings.SetVariable(AppearanceSettingsKeys.Motion, next.Motion);
    }

    private IUserSettings UserSettings() => Brain.Get<IUserSettings>(new DigitalBrain.NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey));
}
