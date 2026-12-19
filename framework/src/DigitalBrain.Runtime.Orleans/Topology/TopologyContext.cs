using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;

namespace DigitalBrain.Runtime.Orleans;

public sealed record TopologyContext(
    Topology Topology,
    StateHome Home,
    IConfiguration Configuration,
    IReadOnlyList<ModuleManifest> Modules,
    int SiloPort,
    int GatewayPort)
{
    public const string SiloPortKey = "Orleans:Endpoints:SiloPort";

    public const string GatewayPortKey = "Orleans:Endpoints:GatewayPort";

    public const int DefaultSiloPort = 11111;

    public const int NoGateway = 0;

    public static TopologyContext Create(Topology topology, StateHome home, IConfiguration configuration, IReadOnlyList<ModuleManifest> modules)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new(topology, home, configuration, modules,
            configuration.GetValue(SiloPortKey, DefaultSiloPort),
            configuration.GetValue(GatewayPortKey, NoGateway));
    }
}
