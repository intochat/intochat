using IntoChat.Contracts;
using IntoChat.Neurons;

namespace IntoChat.Orleans.Contracts;

public sealed record SiloSummary(
    string Address,
    string Status,
    string? HostName = null,
    DateTimeOffset? StartTimeUtc = null);

public sealed record ClusterInfo(
    string ClusterId,
    string ServiceId,
    string StorageProvider,
    bool DashboardEnabled,
    string DashboardBasePath,
    SiloSummary[] Silos);

[Signal("orleans.cluster-changed")]
public sealed record ClusterChanged(string ClusterId, int ActiveSilos) : Signal;

[NeuronAlias("orleans.cluster")]
public interface IOrleansCluster : INeuron
{
    Task<ClusterInfo> GetInfo(CancellationToken cancellationToken = default);
}
