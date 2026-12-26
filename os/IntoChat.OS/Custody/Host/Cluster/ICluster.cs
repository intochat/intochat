using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;

namespace IntoChat.Host.Cluster;

public sealed record SiloView(
    string Name,
    string Address,
    string Status,
    string? Role,
    string Sha);

public sealed record ClusterSnapshot(SiloView[] Silos, long Version);

[NeuronAlias("orleans.cluster"), DefaultNeuronType("orleans.cluster")]
public interface ICluster
{
    Task<ClusterSnapshot> Read();
    static string Key(string brainId) => $"{brainId}/orleans/cluster";
}
