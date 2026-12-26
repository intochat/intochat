using IntoChat.Software.Mesh;
using IntoChat.Software.Mesh.Contracts;
using IntoChat.Software.Mesh.Runtime.Mesh.Neurons;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Software.Mesh.Runtime.Mesh.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Software.Mesh.Runtime.Mesh;

internal sealed partial class KernelMeshSettingsPort(
    MeshOptions options,
    DynamicMeshTrustStore trustStore,
    ILogger<KernelMeshSettingsPort>? logger = null,
    TimeProvider? clock = null) : IMeshSettingsPort
{
    private const int MeshKestrelDefaultPort = 7443;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<KernelMeshSettingsPort>.Instance;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public string? LocalWireGuardPublicKeyBase64 => null;

    public HostMeshTunnelStatus GetTunnelStatus()
        => new(HostMeshTunnelMode.DirectTls7443, 0, 0, string.Empty, options.Socks5ProxyUri, null, []);

    public Task<HostMeshTunnelStatus> ReconcilePeersAsync(
        IReadOnlyList<MeshPeerTarget> peers,
        bool probeStun,
        CancellationToken ct = default)
        => Task.FromResult(new HostMeshTunnelStatus(
            peers.Count > 0 ? HostMeshTunnelMode.DirectTls7443 : HostMeshTunnelMode.IdleZeroWanPorts,
            peers.Count,
            0,
            string.Empty,
            options.Socks5ProxyUri,
            null,
            [.. peers.Select(p => new HostMeshPeerRoute(p.PeerId, HostMeshTunnelMode.DirectTls7443, p.EndpointUri, null, options.Socks5ProxyUri, _clock.GetUtcNow()))]));

    public Task<HostGeneratedMeshInvite> GenerateInviteAsync(
        string brainId,
        string displayName,
        DateTimeOffset issuedAtUtc,
        CancellationToken ct = default)
    {
        var port = options.MeshPort > 0 ? options.MeshPort : MeshKestrelDefaultPort;
        var hints = CollectEndpointHints(port, _logger);
        if (hints.Count == 0)
        {
            hints.Add($"https://127.0.0.1:{port}");
        }

        return Task.FromResult(BuildSignedInvite(brainId, displayName, issuedAtUtc, hints));
    }

    private HostGeneratedMeshInvite BuildSignedInvite(
        string brainId,
        string displayName,
        DateTimeOffset issuedAtUtc,
        List<string> hints)
    {
        using var signingKey = trustStore.ExportLocalSigningKeyCopy();
        var wgPub = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var card = new SovereignPeerCard(
            BrainId: brainId,
            DisplayName: displayName,
            PeerSigningSpkiBase64: Convert.ToBase64String(signingKey.ExportSubjectPublicKeyInfo()),
            WireGuardCurve25519PublicKeyBase64: wgPub,
            EndpointHints: [.. hints.Distinct(StringComparer.OrdinalIgnoreCase)],
            IssuedAtUtc: issuedAtUtc);
        var uri = SovereignPeerInviteUri.Encode(card, signingKey);
        return new HostGeneratedMeshInvite(uri, SovereignPeerInviteUri.RenderQrSvg(uri, pixelsPerModule: 4));
    }

    internal static List<string> CollectEndpointHints(int meshPort, ILogger? logger = null)
    {
        var hints = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (IsEligibleInterface(nic))
                {
                    AppendInterfaceAddresses(hints, nic, meshPort);
                }
            }
        }
        catch (Exception ex) when (ex is NetworkInformationException or SocketException)
        {
            if (logger is not null) { LogLanHintScanSkipped(logger, ex); }
        }

        return hints;
    }

    private static bool IsEligibleInterface(NetworkInterface nic)
        => nic.OperationalStatus == OperationalStatus.Up
            && nic.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel);

    private static void AppendInterfaceAddresses(List<string> hints, NetworkInterface nic, int meshPort)
    {
        foreach (var uni in nic.GetIPProperties().UnicastAddresses)
        {
            var ip = uni.Address;
            if (!IPAddress.IsLoopback(ip) && !ip.IsIPv6LinkLocal
                && ip.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
            {
                hints.Add($"https://{FormatHostForUri(ip)}:{meshPort}");
            }
        }
    }

    private static string FormatHostForUri(IPAddress ip)
        => ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped enumerating local network interfaces for Mesh endpoint hints.")]
    private static partial void LogLanHintScanSkipped(ILogger logger, Exception exception);
}
