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

public sealed record LanPeerInfo(string BrainId, string HostName, string Address, int MeshPort, DateTimeOffset LastSeenUtc);

public sealed class LanMeshBeacon(
    MeshOptions options,
    ILogger<LanMeshBeacon>? logger = null,
    string? localBrainId = null) : IHostedService, IAsyncDisposable
{
    public const int DefaultPort = 41973;
    private static readonly TimeSpan BroadcastInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PeerTtl = TimeSpan.FromSeconds(15);

    private readonly ILogger<LanMeshBeacon> _logger = logger ?? NullLogger<LanMeshBeacon>.Instance;
    private readonly string _localBrainId = string.IsNullOrWhiteSpace(localBrainId) ? $"{Environment.MachineName}-{Environment.ProcessId}" : localBrainId;
    private readonly ConcurrentDictionary<string, LanPeerInfo> _peers = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private Task? _broadcastTask;
    private UdpClient? _udp;

    public IReadOnlyList<LanPeerInfo> GetActivePeers()
    {
        var cutoff = DateTimeOffset.UtcNow - PeerTtl;
        foreach (var kvp in _peers) { if (kvp.Value.LastSeenUtc < cutoff) { _ = _peers.TryRemove(kvp.Key, out _); } }
        return _peers.Values.OrderBy(static p => p.HostName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.EnableLanDiscovery) { return Task.CompletedTask; }
        try
        {
            var port = options.LanDiscoveryPort > 0 ? options.LanDiscoveryPort : DefaultPort;
            var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            udp.EnableBroadcast = true;
            _udp = udp;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _listenTask = ListenLoopAsync(udp, _cts.Token);
            _broadcastTask = BroadcastLoopAsync(udp, port, _cts.Token);
        }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "LAN mesh discovery beacon could not bind UDP port.");
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts is not null) { await _cts.CancelAsync().ConfigureAwait(false); }
        _udp?.Dispose();
        _udp = null;
        if (_listenTask is not null) { await _listenTask.ConfigureAwait(false); }
        if (_broadcastTask is not null) { await _broadcastTask.ConfigureAwait(false); }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _cts?.Dispose();
    }

    private async Task BroadcastLoopAsync(UdpClient udp, int port, CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new LanBeaconPacket(_localBrainId, Environment.MachineName, options.MeshPort), LanBeaconJsonContext.Default.LanBeaconPacket));
        var target = new IPEndPoint(IPAddress.Broadcast, port);
        using var timer = new PeriodicTimer(BroadcastInterval);
        while (!ct.IsCancellationRequested)
        {
            await TryBroadcastOnceAsync(udp, payload, target, ct).ConfigureAwait(false);
            if (!await WaitNextTickAsync(timer, ct).ConfigureAwait(false)) { break; }
        }
    }

    private async Task TryBroadcastOnceAsync(UdpClient udp, byte[] payload, IPEndPoint target, CancellationToken ct)
    {
        try { _ = await udp.SendAsync(payload, target, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { _logger.LogDebug("LAN mesh beacon broadcast cancelled."); }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException) { _logger.LogDebug(ex, "LAN mesh beacon broadcast failed."); }
    }

    private static async Task<bool> WaitNextTickAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return false; }
    }

    private async Task ListenLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var received = await TryReceivePacketAsync(udp, ct).ConfigureAwait(false);
            if (!received.HasValue) { break; }
            RecordDiscoveredPeer(received.Value);
        }
    }

    private async Task<UdpReceiveResult?> TryReceivePacketAsync(UdpClient udp, CancellationToken ct)
    {
        try { return await udp.ReceiveAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return null; }
        catch (ObjectDisposedException) { return null; }
        catch (Exception ex) when (ex is SocketException or IOException) { _logger.LogDebug(ex, "LAN mesh beacon receive failed."); return default(UdpReceiveResult); }
    }

    private void RecordDiscoveredPeer(UdpReceiveResult result)
    {
        if (result.Buffer is not { Length: > 0 }) { return; }
        try
        {
            var packet = JsonSerializer.Deserialize(result.Buffer, LanBeaconJsonContext.Default.LanBeaconPacket);
            if (packet is null || string.IsNullOrWhiteSpace(packet.BrainId) || string.Equals(packet.BrainId, _localBrainId, StringComparison.OrdinalIgnoreCase)) { return; }
            _peers[packet.BrainId] = new LanPeerInfo(
                packet.BrainId,
                string.IsNullOrWhiteSpace(packet.HostName) ? result.RemoteEndPoint.Address.ToString() : packet.HostName,
                result.RemoteEndPoint.Address.ToString(),
                packet.MeshPort > 0 ? packet.MeshPort : options.MeshPort,
                DateTimeOffset.UtcNow);
        }
        catch (JsonException ex) { _logger.LogDebug(ex, "Malformed LAN mesh beacon packet ignored."); }
    }
}

internal sealed record LanBeaconPacket(string BrainId, string HostName, int MeshPort);

[JsonSerializable(typeof(LanBeaconPacket))]
internal sealed partial class LanBeaconJsonContext : JsonSerializerContext;
