using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Installations;

/// <summary>
/// The <see cref="IInstallationStore"/> as a service: resolves the current brain's <c>apps.installations</c> neuron through
/// the registered <see cref="INeuronProxies"/> (or the host's silo resolver). Services that run outside a neuron turn
/// (AppInstaller, InstallationService, the API edge) read and write the ledger through this adapter.
/// </summary>
internal sealed class InstallationStoreProvider(IServiceProvider services) : IInstallationStore
{
    private const string Type = "apps.installations";
    private const string Key = "main";

    private IInstallationStore In(string? scope)
    {
        var brain = scope ?? BrainScope.CurrentId();
        var id = new NeuronId(new BrainId(brain), Type, Key);
        return services.GetService<INeuronProxies>() is { } proxies
            ? proxies.Get<IInstallationStore>(id)
            : SiloNeurons.Get<IInstallationStore>(services, id);
    }

    public async Task<Installation[]> List(CancellationToken ct = default)
    {
        var scope = BrainScope.CurrentId();
        return await In(scope).List(ct).ConfigureAwait(true);
    }

    public async Task<Installation?> Read(CapabilityRef id, CancellationToken ct = default)
    {
        var scope = BrainScope.CurrentId();
        return await In(scope).Read(id, ct).ConfigureAwait(true);
    }

    public async Task<Installation> Write(Installation installation, CancellationToken ct = default)
    {
        var scope = BrainScope.CurrentId();
        return await In(scope).Write(installation, ct).ConfigureAwait(true);
    }

    public async Task<bool> Remove(CapabilityRef id, CancellationToken ct = default)
    {
        var scope = BrainScope.CurrentId();
        return await In(scope).Remove(id, ct).ConfigureAwait(true);
    }

    public async Task<string[]> ListMigrated(CancellationToken ct = default)
    {
        var scope = BrainScope.CurrentId();
        return await In(scope).ListMigrated(ct).ConfigureAwait(true);
    }

    public async Task MarkMigrated(string[] keys, CancellationToken ct = default)
    {
        var scope = BrainScope.CurrentId();
        await In(scope).MarkMigrated(keys, ct).ConfigureAwait(true);
    }
}
