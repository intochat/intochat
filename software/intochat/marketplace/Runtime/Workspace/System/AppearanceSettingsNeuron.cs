using IntoChat.Sdk.Settings;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.System;

[Neuron("os.appearance", Stateless = true)]
internal sealed class AppearanceSettingsNeuron(
    NeuronId id,
    IContractBridgeResolver? contractBridge = null,
    INeuronProxies? proxies = null) : IAppearanceSettings
{
    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> _, CancellationToken __ = default)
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
        return contractBridge is not null && contractBridge.TryResolve<IUserSettings>(target, out var typed) && typed is not null
            ? typed
            : proxies is not null
                ? proxies.Get<IUserSettings>(target)
                : throw new InvalidOperationException($"No contract bridge or neuron proxy is registered for '{typeof(IUserSettings).FullName}' ({target}).");
    }
}
