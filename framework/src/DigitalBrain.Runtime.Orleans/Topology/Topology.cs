namespace DigitalBrain.Runtime.Orleans;

/// <summary>Where a host runs. One value selects one implementation (P2-D-09).</summary>
public enum Topology
{
    /// <summary>Everything on this machine.</summary>
    Local,

    /// <summary>Local plus a connection to a cloud server.</summary>
    LocalCloud,

    /// <summary>Hosted in the cloud.</summary>
    Cloud,

    /// <summary>Bare-metal single-silo hardware appliance.</summary>
    BareMetal,
}

/// <summary>Configuration spelling of <see cref="Topology"/>.</summary>
public static class TopologyExtensions
{
    /// <summary>The value written to <see cref="RuntimeOptions.TopologyKey"/>: <c>local</c>, <c>local+cloud</c>, <c>cloud</c> or <c>bare-metal</c>.</summary>
    public static string ToConfigValue(this Topology topology) => topology switch
    {
        Topology.Local => "local",
        Topology.LocalCloud => "local+cloud",
        Topology.Cloud => "cloud",
        Topology.BareMetal => "bare-metal",
        _ => throw new ArgumentOutOfRangeException(nameof(topology)),
    };
}
