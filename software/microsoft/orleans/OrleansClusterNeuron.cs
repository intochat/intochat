using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using IntoChat.Neurons;
using Microsoft.Software.Orleans.Contracts;
using Microsoft.Extensions.Options;

namespace Microsoft.Software.Orleans;

[Neuron("orleans.cluster", Stateless = true)]
internal sealed class OrleansClusterNeuron(
    NeuronId id,
    IOptions<OrleansOptions> options,
    IGrainFactory? grains = null) : IOrleansCluster
{
    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> _, CancellationToken __ = default)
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
            catch (OrleansException)
            {
                // Silo may not be active in unit-test or detached contexts.
            }
            catch (InvalidOperationException)
            {
                // Silo may not be active in unit-test or detached contexts.
            }
            catch (TimeoutException)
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