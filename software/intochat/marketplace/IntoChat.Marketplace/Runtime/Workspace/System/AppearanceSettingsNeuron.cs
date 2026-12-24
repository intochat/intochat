using System.Runtime.CompilerServices;
using IntoChat.Invocation;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Apps;

internal static class AppearanceSettingsBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IAppearanceSettings>(
            "os.appearance",
            static (sp, id) => new AppearanceSettingsNeuron(id, sp));
    }
}

[Neuron("os.appearance"), StatelessNeuron]
internal sealed class AppearanceSettingsNeuron(NeuronId id, IServiceProvider services) : INeuron, IAppearanceSettings
{
    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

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

    private IUserSettings UserSettings()
    {
        var target = new DigitalBrain.NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey);
        return ContractGrainBridge.TryResolve(services, typeof(IUserSettings), target, out var resolved) && resolved is IUserSettings typed
            ? typed
            : services.GetRequiredService<INeuronProxies>().Get<IUserSettings>(target);
    }
}
