using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Nvidia.Software.Spark.Internal;

internal sealed class NvidiaSparkDiscoveryResponder(
    NvidiaSparkClusterService cluster,
    ILogger<NvidiaSparkDiscoveryResponder>? logger = null) : BackgroundService
{
    private static readonly byte[] ProbeMagic = "INTOCHAT_SPARK_DISCOVER"u8.ToArray();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!cluster.Options.HostMode || !cluster.Options.EnableLanDiscovery)
        {
            return;
        }

        try
        {
            using var udp = new UdpClient(cluster.Options.DiscoveryPort);
            udp.EnableBroadcast = true;
            logger?.LogInformation("NVIDIA Spark UDP discovery responder listening on port {Port}.", cluster.Options.DiscoveryPort);

            while (!stoppingToken.IsCancellationRequested)
            {
                var recv = await udp.ReceiveAsync(stoppingToken).ConfigureAwait(false);
                if (recv.Buffer.AsSpan().IndexOf(ProbeMagic) < 0)
                {
                    continue;
                }

                var health = await cluster.GetHealthAsync(ct: stoppingToken).ConfigureAwait(false);
                var beacon = new SparkDiscoveryBeaconWire(
                    "intochat-pgx-spark",
                    cluster.ResolveGatewayUrl(),
                    cluster.ResolveVoiceWsUrl(),
                    health.Summary,
                    health.Backends,
                    health.Status);
                var payload = JsonSerializer.SerializeToUtf8Bytes(beacon, NvidiaSparkJsonContext.Default.SparkDiscoveryBeaconWire);
                await udp.SendAsync(payload, recv.RemoteEndPoint, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (SocketException ex)
        {
            logger?.LogWarning(ex, "NVIDIA Spark UDP discovery failed on port {Port}.", cluster.Options.DiscoveryPort);
        }
    }
}
