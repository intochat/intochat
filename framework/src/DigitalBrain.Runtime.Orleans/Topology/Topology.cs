namespace DigitalBrain.Runtime.Orleans;

public enum Topology
{
    Local,

    LocalCloud,

    Cloud,

    BareMetal,
}

public static class TopologyExtensions
{
    public static string ToConfigValue(this Topology topology) => topology switch
    {
        Topology.Local => "local",
        Topology.LocalCloud => "local+cloud",
        Topology.Cloud => "cloud",
        Topology.BareMetal => "bare-metal",
        _ => throw new ArgumentOutOfRangeException(nameof(topology)),
    };
}
