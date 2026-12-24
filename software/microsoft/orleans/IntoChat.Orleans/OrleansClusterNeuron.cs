using System.Runtime.CompilerServices;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Orleans.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Orleans;

internal static class OrleansClusterBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IOrleansCluster>(
            "orleans.cluster",
            static (sp, id) => new OrleansClusterNeuron(
                id,
                sp.GetRequiredService<IOptions<OrleansOptions>>(),
                sp.GetService<IGrainFactory>()));
    }
}

[Neuron("orleans.cluster"), StatelessNeuron]
public sealed class OrleansClusterNeuron(
    NeuronId id,
    IOptions<OrleansOptions> options,
    IGrainFactory? grains = null) : INeuron, IOrleansCluster
{
    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    public async Task<ClusterInfo> GetInfo(CancellationToken cancellationToken = default)
    {
        var opts = options.Value;
        SiloSummary[] silos = [];
        if (grains is not null)
        {
            try
            {
                var mgmt = grains.GetGrain<IManagementGrain>(0);
#pragma warning disable CA2016
                var hosts = await mgmt.GetDetailedHosts(onlyActive: false).WaitAsync(cancellationToken);
#pragma warning restore CA2016
                silos = [.. hosts.Select(static h => new SiloSummary(
                    h.SiloAddress.ToString(),
                    h.Status.ToString(),
                    h.HostName,
                    h.StartTime))];
            }
            catch
            {
                // Silo may not be active in unit-test or detached contexts.
            }
        }

        return new ClusterInfo(
            opts.ClusterId,
            opts.ServiceId,
            "orleans",
            opts.DashboardEnabled,
            opts.DashboardBasePath,
            silos);
    }
}
