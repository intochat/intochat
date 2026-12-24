using IntoChat.Neurons;
using IntoChat.Orleans.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Orleans;

[Neuron("orleans.cluster")]
public sealed class OrleansClusterNeuron(
    IOptions<OrleansOptions> options,
    IGrainFactory? grains = null) : Neuron, IOrleansCluster
{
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
