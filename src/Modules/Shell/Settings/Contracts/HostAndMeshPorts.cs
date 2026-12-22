using IntoChat.Mesh;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.OS.Apps.Settings;

public enum HostSystemUpdatePhase
{
    Idle = 0,
    Checking = 1,
    UpdateAvailable = 2,
    Staging = 3,
    Verifying = 4,
    ReadyToReboot = 5,
    Error = 6,
}

public sealed record HostSystemUpdateRelease(
    string Version,
    string? Channel = null,
    string? Sha256 = null);

public sealed record HostSystemUpdateSnapshot(
    string ActiveSlot,
    string CurrentVersion,
    string? StagedSlotVersion,
    bool DmVerityVerified,
    HostSystemUpdatePhase Phase,
    HostSystemUpdateRelease? AvailableRelease = null,
    string? Error = null);

public sealed record HostSiliconReport(
    int OpenWanTcpPortsCount,
    int PanelRefreshRateHz,
    bool D3ColdIdleEntryVerified);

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

public sealed record HostTunnelStatus(bool IsOn, bool IsManaged, string HomeBrain);

public interface IHostHardwareStatusPort
{
    bool IsPinVaultConfigured { get; }
    Task<PinVaultStatusSnapshot> ReadPinVaultStatusAsync(CancellationToken ct = default);
    Task<string> UnlockPinVaultWithGuiAsync(string? entryName, CancellationToken ct = default);
    Task<string> MigratePinVaultLegacyAsync(string? entryName, CancellationToken ct = default);

    bool IsSystemUpdateAvailable { get; }
    Task<HostSystemUpdateSnapshot?> GetSystemUpdateStatusAsync(CancellationToken ct = default);
    Task<HostSystemUpdateSnapshot> CheckForSystemUpdateAsync(CancellationToken ct = default);
    Task<HostSystemUpdateSnapshot> StageSystemUpdateAsync(CancellationToken ct = default);
    Task RebootIntoStagedUpdateAsync(CancellationToken ct = default);
    Task<HostSiliconReport> RunSiliconSelfTestAsync(CancellationToken ct = default);

    HostTunnelStatus? GetWebhooksTunnelStatus();
    Task SetWebhooksTunnelAsync(bool on, CancellationToken ct = default);
}

public interface IMeshSettingsPort
{
    string? LocalWireGuardPublicKeyBase64 { get; }
    HostMeshTunnelStatus GetTunnelStatus();
    Task<HostMeshTunnelStatus> ReconcilePeersAsync(IReadOnlyList<MeshPeerTarget> peers, bool probeStun, CancellationToken ct = default);
    Task<HostGeneratedMeshInvite> GenerateInviteAsync(string brainId, string displayName, DateTimeOffset issuedAtUtc, CancellationToken ct = default);
}
