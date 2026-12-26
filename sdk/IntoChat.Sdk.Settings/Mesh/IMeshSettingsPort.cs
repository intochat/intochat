using IntoChat.Mesh;

namespace IntoChat.Apps.Settings;

public enum HostMeshTunnelMode
{
    IdleZeroWanPorts = 0,
    UserspaceWireGuard = 1,
    DirectTls7443 = 2,
    BlindRelayFallback = 3,
}

[GenerateSerializer]
public sealed record HostMeshPeerRoute(
    [property: Id(0)] string PeerId,
    [property: Id(1)] HostMeshTunnelMode Mode,
    [property: Id(2)] string EffectiveEndpointUri,
    [property: Id(3)] string? WireGuardEndpointHint,
    [property: Id(4)] string? Socks5ProxyUri,
    [property: Id(5)] DateTimeOffset UpdatedAtUtc);

[GenerateSerializer]
public sealed record HostMeshTunnelStatus(
    [property: Id(0)] HostMeshTunnelMode ActiveMode,
    [property: Id(1)] int PairedPeerCount,
    [property: Id(2)] int OpenWanPortCount,
    [property: Id(3)] string LocalWireGuardPublicKeyBase64,
    [property: Id(4)] string? ActiveSocks5ProxyUri,
    [property: Id(5)] string? ReflexiveEndpointHint,
    [property: Id(6)] HostMeshPeerRoute[] Routes);

[GenerateSerializer]
public sealed record HostGeneratedMeshInvite(
    [property: Id(0)] string Uri,
    [property: Id(1)] string QrSvg);

public interface IMeshSettingsPort
{
    string? LocalWireGuardPublicKeyBase64 { get; }
    HostMeshTunnelStatus GetTunnelStatus();
    Task<HostMeshTunnelStatus> ReconcilePeersAsync(IReadOnlyList<MeshPeerTarget> peers, bool probeStun, CancellationToken ct = default);
    Task<HostGeneratedMeshInvite> GenerateInviteAsync(string brainId, string displayName, DateTimeOffset issuedAtUtc, CancellationToken ct = default);
}
