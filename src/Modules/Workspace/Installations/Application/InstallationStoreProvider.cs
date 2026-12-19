using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Installations;

internal sealed class InstallationStoreProvider(IServiceProvider services) : IInstallationStore
{
    private const string Type = "apps.installations";
    private const string Key = "main";

    private IInstallationStore In(string? scope)
    {
        var brain = scope ?? BrainScope.CurrentId();
        var id = new NeuronId(new BrainId(brain), Type, Key);
        return services.GetService<INeuronProxies>() is { } proxies ? proxies.Get<IInstallationStore>(id) : SiloNeurons.Get<IInstallationStore>(services, id);
    }

    public async Task<Installation[]> List(CancellationToken ct = default) => await In(BrainScope.CurrentId()).List(ct).ConfigureAwait(true);
    public async Task<Installation?> Read(CapabilityRef id, CancellationToken ct = default) => await In(BrainScope.CurrentId()).Read(id, ct).ConfigureAwait(true);
    public async Task<Installation> Write(Installation installation, CancellationToken ct = default) => await In(BrainScope.CurrentId()).Write(installation, ct).ConfigureAwait(true);
    public async Task<bool> Remove(CapabilityRef id, CancellationToken ct = default) => await In(BrainScope.CurrentId()).Remove(id, ct).ConfigureAwait(true);
    public async Task<string[]> ListMigrated(CancellationToken ct = default) => await In(BrainScope.CurrentId()).ListMigrated(ct).ConfigureAwait(true);
    public async Task MarkMigrated(string[] keys, CancellationToken ct = default) => await In(BrainScope.CurrentId()).MarkMigrated(keys, ct).ConfigureAwait(true);
}
