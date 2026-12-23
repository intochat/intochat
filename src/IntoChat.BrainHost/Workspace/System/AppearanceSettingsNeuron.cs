namespace IntoChat.Modules.Apps;

[Neuron("os.appearance"), StatelessNeuron]
internal sealed class AppearanceSettingsNeuron : Neuron, IAppearanceSettings
{
    public async Task<AppearanceSettings> Read(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return AppearanceSettingsMapping.From(await UserSettings().Read());
    }

    public async Task Apply(AppearanceSettings next, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(next);
        cancellationToken.ThrowIfCancellationRequested();

        await UserSettings().Patch(new PreferencesPatch(
            Appearance: new AppearancePatch(next.Mode, next.Preset, next.Tone, next.Accent, next.Density, next.Radius, next.Motion),
            Locale: new LocalizationPatch(next.Language, next.TimeZone, next.DateFormat)));
    }

    private IUserSettings UserSettings() => Get<IUserSettings>(new DigitalBrain.NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey));
}
