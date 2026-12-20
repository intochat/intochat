using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Apps.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Kernel.AspireServer;

internal sealed partial class KernelMeshSettingsPort(
    MeshOptions options,
    DynamicMeshTrustStore trustStore,
    UserspaceWireGuardTunnelSupervisor tunnelSupervisor,
    StunHolePuncher? stunHolePuncher = null,
    ILogger<KernelMeshSettingsPort>? logger = null) : IMeshSettingsPort
{
    private const int MeshKestrelDefaultPort = 7443;
    private readonly StunHolePuncher _stun = stunHolePuncher ?? new StunHolePuncher();
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<KernelMeshSettingsPort>.Instance;

    public string? LocalWireGuardPublicKeyBase64 => tunnelSupervisor.LocalWireGuardPublicKeyBase64;

    public HostMeshTunnelStatus GetTunnelStatus() => MapStatus(tunnelSupervisor.GetStatus());

    public async Task<HostMeshTunnelStatus> ReconcilePeersAsync(
        IReadOnlyList<MeshPeerTarget> peers,
        bool probeStun,
        CancellationToken ct = default)
        => MapStatus(await tunnelSupervisor.ReconcilePeersAsync(peers, probeStun, ct));

    public async Task<HostGeneratedMeshInvite> GenerateInviteAsync(
        string brainId,
        string displayName,
        DateTimeOffset issuedAtUtc,
        CancellationToken ct = default)
    {
        var port = options.MeshPort > 0 ? options.MeshPort : MeshKestrelDefaultPort;
        var hints = CollectEndpointHints(port, _logger);
        await AppendStunHintsAsync(hints, port, ct);
        if (hints.Count == 0)
        {
            hints.Add($"https://127.0.0.1:{port}");
        }

        return BuildSignedInvite(brainId, displayName, issuedAtUtc, hints);
    }

    private async Task AppendStunHintsAsync(List<string> hints, int port, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.StunServerUri))
        {
            return;
        }

        var reflexive = await _stun.DiscoverReflexiveEndpointAsync(
            options.StunServerUri,
            timeout: TimeSpan.FromMilliseconds(750),
            ct: ct);
        if (reflexive is not null)
        {
            hints.Add($"https://{FormatHostForUri(reflexive.Address)}:{port}");
            hints.Add($"wg://{FormatHostForUri(reflexive.Address)}:{reflexive.Port}");
        }
    }

    private HostGeneratedMeshInvite BuildSignedInvite(
        string brainId,
        string displayName,
        DateTimeOffset issuedAtUtc,
        List<string> hints)
    {
        using var signingKey = trustStore.ExportLocalSigningKeyCopy();
        var wgPub = string.IsNullOrWhiteSpace(tunnelSupervisor.LocalWireGuardPublicKeyBase64)
            ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            : tunnelSupervisor.LocalWireGuardPublicKeyBase64;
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

    private static HostMeshTunnelStatus MapStatus(MeshTunnelSupervisorStatus status)
        => new(
            MapMode(status.ActiveMode),
            status.PairedPeerCount,
            status.OpenWanPortCount,
            status.LocalWireGuardPublicKeyBase64,
            status.ActiveSocks5ProxyUri,
            status.ReflexiveEndpointHint,
            [.. status.Routes.Select(static r => new HostMeshPeerRoute(r.PeerId, MapMode(r.Mode), r.EffectiveEndpointUri, r.WireGuardEndpointHint, r.Socks5ProxyUri, r.UpdatedAtUtc))]);

    private static HostMeshTunnelMode MapMode(MeshTunnelTransportMode mode) => mode switch
    {
        MeshTunnelTransportMode.UserspaceWireGuard => HostMeshTunnelMode.UserspaceWireGuard,
        MeshTunnelTransportMode.DirectTls7443 => HostMeshTunnelMode.DirectTls7443,
        MeshTunnelTransportMode.BlindRelayFallback => HostMeshTunnelMode.BlindRelayFallback,
        _ => HostMeshTunnelMode.IdleZeroWanPorts,
    };

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped enumerating local network interfaces for Mesh endpoint hints.")]
    private static partial void LogLanHintScanSkipped(ILogger logger, Exception exception);
}
