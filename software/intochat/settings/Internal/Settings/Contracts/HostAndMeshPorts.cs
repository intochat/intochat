namespace IntoChat.Software.Settings.Internal.Settings.Contracts;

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

[Orleans.GenerateSerializer]
public sealed record HostSystemUpdateRelease(
    [property: Orleans.Id(0)] string Version,
    [property: Orleans.Id(1)] string? Channel = null,
    [property: Orleans.Id(2)] string? Sha256 = null);

[Orleans.GenerateSerializer]
public sealed record HostSystemUpdateSnapshot(
    [property: Orleans.Id(0)] string ActiveSlot,
    [property: Orleans.Id(1)] string CurrentVersion,
    [property: Orleans.Id(2)] string? StagedSlotVersion,
    [property: Orleans.Id(3)] bool DmVerityVerified,
    [property: Orleans.Id(4)] HostSystemUpdatePhase Phase,
    [property: Orleans.Id(5)] HostSystemUpdateRelease? AvailableRelease = null,
    [property: Orleans.Id(6)] string? Error = null);

[Orleans.GenerateSerializer]
public sealed record HostSiliconReport(
    [property: Orleans.Id(0)] int OpenWanTcpPortsCount,
    [property: Orleans.Id(1)] int PanelRefreshRateHz,
    [property: Orleans.Id(2)] bool D3ColdIdleEntryVerified);

public interface IHostHardwareStatusPort
{
    bool IsSystemUpdateAvailable { get; }
    Task<HostSystemUpdateSnapshot?> GetSystemUpdateStatusAsync(CancellationToken ct = default);
    Task<HostSystemUpdateSnapshot> CheckForSystemUpdateAsync(CancellationToken ct = default);
    Task<HostSystemUpdateSnapshot> StageSystemUpdateAsync(CancellationToken ct = default);
    Task RebootIntoStagedUpdateAsync(CancellationToken ct = default);
    Task<HostSiliconReport> RunSiliconSelfTestAsync(CancellationToken ct = default);
}