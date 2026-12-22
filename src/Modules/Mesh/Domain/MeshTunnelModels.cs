namespace IntoChat.Mesh.Domain;

public enum MeshTunnelTransportMode
{
    IdleZeroWanPorts = 0,
    UserspaceWireGuard = 1,
    DirectTls7443 = 2,
    BlindRelayFallback = 3,
}

public sealed record MeshPeerTunnelRoute(
    string PeerId,
    MeshTunnelTransportMode Mode,
    string EffectiveEndpointUri,
    string? WireGuardEndpointHint,
    string? Socks5ProxyUri,
    DateTimeOffset UpdatedAtUtc);

public sealed record MeshTunnelSupervisorStatus(
    MeshTunnelTransportMode ActiveMode,
    int PairedPeerCount,
    int OpenWanPortCount,
    string LocalWireGuardPublicKeyBase64,
    string? ActiveSocks5ProxyUri,
    string? ReflexiveEndpointHint,
    MeshPeerTunnelRoute[] Routes);
