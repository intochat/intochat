using IntoChat.Contracts;
using IntoChat.Neurons;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace Microsoft.Software.Orleans.Contracts;

[GenerateSerializer]
public sealed record SiloSummary(
    [property: Id(0)] string Address,
    [property: Id(1)] string Status,
    [property: Id(2)] string? HostName = null,
    [property: Id(3)] DateTimeOffset? StartTimeUtc = null);

[GenerateSerializer]
public sealed record ClusterInfo(
    [property: Id(0)] string ClusterId,
    [property: Id(1)] string ServiceId,
    [property: Id(2)] string StorageProvider,
    [property: Id(3)] bool DashboardEnabled,
    [property: Id(4)] string DashboardBasePath,
    [property: Id(5)] SiloSummary[] Silos);

[Signal("orleans.cluster-changed")]
public sealed record ClusterChanged(string ClusterId, int ActiveSilos) : Signal;

[NeuronAlias("orleans.cluster")]
public interface IOrleansCluster
{
    Task<ClusterInfo> GetInfo(CancellationToken cancellationToken = default);
}
