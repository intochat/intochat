namespace IntoChat.Apps.Settings;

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

public interface IHostHardwareStatusPort
{
    bool IsSystemUpdateAvailable { get; }
    Task<HostSystemUpdateSnapshot?> GetSystemUpdateStatusAsync(CancellationToken ct = default);
    Task<HostSystemUpdateSnapshot> CheckForSystemUpdateAsync(CancellationToken ct = default);
    Task<HostSystemUpdateSnapshot> StageSystemUpdateAsync(CancellationToken ct = default);
    Task RebootIntoStagedUpdateAsync(CancellationToken ct = default);
    Task<HostSiliconReport> RunSiliconSelfTestAsync(CancellationToken ct = default);
}
