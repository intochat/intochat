using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Nvidia.Software.Spark.Internal;

/// <summary>
/// Answers a desktop that looks for a cluster by broadcast. The answer comes from the status cache, so it is sent at once. An
/// answer that fails costs only that answer, and a port that fails is opened again.
/// </summary>
internal sealed class NvidiaSparkDiscoveryResponder(
    NvidiaSparkClusterService cluster,
    SparkStatusCache status,
    ISparkDatagramPort port,
    ILogger<NvidiaSparkDiscoveryResponder>? logger = null) : BackgroundService
{
    public static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    private static readonly byte[] ProbeMagic = "INTOCHAT_SPARK_DISCOVER"u8.ToArray();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!cluster.Options.HostMode || !cluster.Options.EnableLanDiscovery)
        {
            return;
        }

        if (status.GatewayUrl is null)
        {
            logger?.LogWarning("No PublicHost is set for the NVIDIA Spark gateway. Discovery answers have no address, so a desktop cannot use them.");
        }

        var wait = FirstWait;
        while (true)
        {
            try
            {
                using var socket = port.Open(cluster.Options.DiscoveryPort);
                logger?.LogInformation("NVIDIA Spark UDP discovery responder listening on port {Port}.", cluster.Options.DiscoveryPort);
                while (true)
                {
                    var request = await socket.ReceiveAsync(stoppingToken).ConfigureAwait(false);
                    wait = FirstWait;
                    await AnswerAsync(socket, request, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                logger?.LogWarning(ex, "NVIDIA Spark UDP discovery failed on port {Port}. It tries again in {Wait}.", cluster.Options.DiscoveryPort, wait);
            }

            await Task.Delay(wait, cluster.Clock, stoppingToken).ConfigureAwait(false);
            wait = wait * 2 < LongestWait ? wait * 2 : LongestWait;
        }
    }

    private async Task AnswerAsync(ISparkDatagramSocket socket, UdpReceiveResult request, CancellationToken ct)
    {
        if (request.Buffer.AsSpan().IndexOf(ProbeMagic) < 0)
        {
            return;
        }

        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(status.GetBeacon(), NvidiaSparkJsonContext.Default.SparkDiscoveryBeaconWire);
            await socket.SendAsync(payload, request.RemoteEndPoint, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger?.LogDebug(ex, "A discovery answer could not be sent.");
        }
    }
}
