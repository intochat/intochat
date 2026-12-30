using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Orleans.Hosting;

namespace IntoChat.Sdk.Orleans;

/// <summary>
/// Allocates OS-assigned free loopback ports for single-silo localhost Orleans clustering
/// so desktop and test hosts never collide on hardcoded 11111/30000 ports.
/// </summary>
public static class LoopbackOrleansPorts
{
    public static int AllocateFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public static ISiloBuilder UseDynamicLocalhostClustering(this ISiloBuilder silo, IConfiguration? configuration = null)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var siloPort = TryParsePort(configuration?["IntoChatOS:Orleans:SiloPort"]) ?? AllocateFreeLoopbackPort();
        var gatewayPort = TryParsePort(configuration?["IntoChatOS:Orleans:GatewayPort"]) ?? AllocateFreeLoopbackPort();
        while (gatewayPort == siloPort)
        {
            gatewayPort = AllocateFreeLoopbackPort();
        }

        return silo.UseLocalhostClustering(siloPort: siloPort, gatewayPort: gatewayPort);
    }

    private static int? TryParsePort(string? raw)
        => int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port > 0
            ? port
            : null;
}
