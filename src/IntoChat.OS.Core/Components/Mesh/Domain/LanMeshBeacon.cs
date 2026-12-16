using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Mesh.Domain;

public sealed record LanPeerInfo(
    string BrainId,
    string HostName,
    string Address,
    int MeshPort,
    DateTimeOffset LastSeenUtc);

public sealed class LanMeshBeacon : IHostedService, IAsyncDisposable
{
    public const int DefaultPort = 41973;
    private static readonly TimeSpan BroadcastInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PeerTtl = TimeSpan.FromSeconds(15);

    private readonly MeshOptions _options;
    private readonly ILogger<LanMeshBeacon> _logger;
    private readonly string _localBrainId;
    private readonly ConcurrentDictionary<string, LanPeerInfo> _peers = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private Task? _broadcastTask;
    private UdpClient? _udp;

    public LanMeshBeacon(
        MeshOptions options,
        ILogger<LanMeshBeacon>? logger = null,
        string? localBrainId = null)
    {
        _options = options;
        _logger = logger ?? NullLogger<LanMeshBeacon>.Instance;
        _localBrainId = string.IsNullOrWhiteSpace(localBrainId)
            ? $"{Environment.MachineName}-{Environment.ProcessId}"
            : localBrainId;
    }

    public IReadOnlyList<LanPeerInfo> GetActivePeers()
    {
        var cutoff = DateTimeOffset.UtcNow - PeerTtl;
        foreach (var kvp in _peers)
        {
            if (kvp.Value.LastSeenUtc < cutoff)
            {
                _peers.TryRemove(kvp.Key, out _);
            }
        }
        return _peers.Values.OrderBy(p => p.HostName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.EnableLanDiscovery)
        {
            return Task.CompletedTask;
        }

        try
        {
            var port = _options.LanDiscoveryPort > 0 ? _options.LanDiscoveryPort : DefaultPort;
            var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            udp.EnableBroadcast = true;
            _udp = udp;

            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _listenTask = ListenLoopAsync(udp, _cts.Token);
            _broadcastTask = BroadcastLoopAsync(udp, port, _cts.Token);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "LAN mesh discovery beacon could not bind UDP port.");
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }

        _udp?.Dispose();
        _udp = null;

        if (_listenTask is not null)
        {
            await _listenTask.ConfigureAwait(false);
        }
        if (_broadcastTask is not null)
        {
            await _broadcastTask.ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _cts?.Dispose();
    }

    private async Task BroadcastLoopAsync(UdpClient udp, int port, CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new LanBeaconPacket(
                BrainId: _localBrainId,
                HostName: Environment.MachineName,
                MeshPort: _options.MeshPort),
            LanBeaconJsonContext.Default.LanBeaconPacket));
        var target = new IPEndPoint(IPAddress.Broadcast, port);

        using var timer = new PeriodicTimer(BroadcastInterval);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await udp.SendAsync(payload, target, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "LAN mesh beacon broadcast failed.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ListenLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await udp.ReceiveAsync(ct).ConfigureAwait(false);
                var packet = JsonSerializer.Deserialize(result.Buffer, LanBeaconJsonContext.Default.LanBeaconPacket);
                if (packet is null ||
                    string.IsNullOrWhiteSpace(packet.BrainId) ||
                    string.Equals(packet.BrainId, _localBrainId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                _peers[packet.BrainId] = new LanPeerInfo(
                    BrainId: packet.BrainId,
                    HostName: string.IsNullOrWhiteSpace(packet.HostName) ? result.RemoteEndPoint.Address.ToString() : packet.HostName,
                    Address: result.RemoteEndPoint.Address.ToString(),
                    MeshPort: packet.MeshPort > 0 ? packet.MeshPort : _options.MeshPort,
                    LastSeenUtc: DateTimeOffset.UtcNow);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "LAN mesh beacon receive failed.");
            }
        }
    }

}

internal sealed record LanBeaconPacket(string BrainId, string HostName, int MeshPort);

[JsonSerializable(typeof(LanBeaconPacket))]
internal sealed partial class LanBeaconJsonContext : JsonSerializerContext;
