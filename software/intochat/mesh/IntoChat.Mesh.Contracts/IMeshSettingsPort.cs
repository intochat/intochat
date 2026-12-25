using IntoChat.Mesh;

namespace IntoChat.Apps.Settings;

public enum HostMeshTunnelMode
{
    IdleZeroWanPorts = 0,
    UserspaceWireGuard = 1,
    DirectTls7443 = 2,
    BlindRelayFallback = 3,
}

public sealed record HostMeshPeerRoute(
    string PeerId,
    HostMeshTunnelMode Mode,
    string EffectiveEndpointUri,
    string? WireGuardEndpointHint,
    string? Socks5ProxyUri,
    DateTimeOffset UpdatedAtUtc);

public sealed record HostMeshTunnelStatus(
    HostMeshTunnelMode ActiveMode,
    int PairedPeerCount,
    int OpenWanPortCount,
    string LocalWireGuardPublicKeyBase64,
    string? ActiveSocks5ProxyUri,
    string? ReflexiveEndpointHint,
    HostMeshPeerRoute[] Routes);

public sealed record HostGeneratedMeshInvite(string Uri, string QrSvg);

public interface IMeshSettingsPort
{
    string? LocalWireGuardPublicKeyBase64 { get; }
    HostMeshTunnelStatus GetTunnelStatus();
    Task<HostMeshTunnelStatus> ReconcilePeersAsync(IReadOnlyList<MeshPeerTarget> peers, bool probeStun, CancellationToken ct = default);
    Task<HostGeneratedMeshInvite> GenerateInviteAsync(string brainId, string displayName, DateTimeOffset issuedAtUtc, CancellationToken ct = default);
}
