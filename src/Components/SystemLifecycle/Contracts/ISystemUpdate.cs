using System.ComponentModel;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.SystemLifecycle;

[JsonConverter(typeof(JsonStringEnumConverter<OsSlot>))]
public enum OsSlot
{
    Unknown = 0,
    SlotA = 1,
    SlotB = 2,
}

[JsonConverter(typeof(JsonStringEnumConverter<SystemUpdatePhase>))]
public enum SystemUpdatePhase
{
    Idle = 0,
    Checking = 1,
    Downloading = 2,
    VerifyingVerity = 3,
    StagingUki = 4,
    ReadyToReboot = 5,
    Failed = 6,
}

[JsonConverter(typeof(JsonStringEnumConverter<OsInstallPhase>))]
public enum OsInstallPhase
{
    HardwareAudit = 0,
    ConfirmAndCustody = 1,
    FlashingAndSealing = 2,
    Completed = 3,
    Failed = 4,
}

public sealed record SignedOsReleaseManifest(
    string Version,
    long SecurityEpoch,
    string Architecture,
    string RootfsImageSha256,
    string DmVerityRootHash,
    string SignedUkiSha256,
    long CompressedBytes,
    byte[] Ed25519Signature,
    string? DownloadUrl = null);

public sealed record SystemUpdateSnapshot(
    string CurrentVersion,
    long MinimumSecurityEpoch,
    OsSlot ActiveSlot,
    OsSlot StandbySlot,
    string ActiveDmVerityRootHash,
    bool SecureBootActive,
    bool Tpm2Pcr7And11Sealed,
    SystemUpdatePhase Phase,
    int ProgressPercent,
    SignedOsReleaseManifest? AvailableRelease,
    string? StagedSlotVersion,
    string? LastError);

public sealed record CandidateNvmeDisk(
    string DevicePath,
    string Model,
    string Serial,
    long CapacityBytes,
    bool IsBootSourceUsb);

public sealed record HardwareInstallReadiness(
    string CpuArchitecture,
    bool CpuMeetsBaseline,
    long TotalRamBytes,
    bool RamMeetsMinimum,
    bool Tpm2Available,
    bool UefiSecureBootSetupMode,
    bool DiscreteGpuOptionRomRequiresThirdPartyCa,
    bool WifiFirmwarePresent,
    string GpuDescription,
    CandidateNvmeDisk[] CandidateDisks);

public sealed record SiliconValidationReport(
    TimeSpan ColdBootToInoVoiceReady,
    bool NvidiaOpenCudaInferencePassed,
    bool D3ColdIdleEntryVerified,
    int PanelRefreshRateHz,
    bool PipeWireAudioGraphHealthy,
    bool IwdWifiFirmwareLoaded,
    int OpenWanTcpPortsCount);

[Signal("system-lifecycle.update-checked")]
public sealed record SystemUpdateChecked(string? AvailableVersion, long? AvailableEpoch) : Signal;

[Signal("system-lifecycle.update-staged")]
public sealed record SystemUpdateStaged(string Version, OsSlot TargetSlot, string DmVerityRootHash) : Signal;

[Signal("system-lifecycle.update-failed")]
public sealed record SystemUpdateFailed(string Reason) : Signal;

[Signal("system-lifecycle.install-completed")]
public sealed record BareMetalInstallCompleted(string TargetDiskPath, bool EnrolledCustomSecureBootKeys) : Signal;

[NeuronAlias("system-update"), DefaultNeuronType(ModuleId), DefaultNeuronKey(DefaultKey)]
[Description("Atomic Ed25519 + dm-verity A/B operating system partition updater with monotonic SecurityEpoch anti-rollback and P2P :7443 LAN/Mesh update caching.")]
public interface ISystemUpdate
{
    const string ModuleId = "system-lifecycle";
    const string DefaultKey = "os";

    [ReadOnlyCall, Interleaves]
    Task<SystemUpdateSnapshot> Status();

    Task<SystemUpdateSnapshot> CheckForUpdate();

    Task<SystemUpdateSnapshot> StageUpdate();

    Task RebootIntoStagedUpdate();

    [ReadOnlyCall, Interleaves]
    Task<SiliconValidationReport> RunSiliconSelfTest();
}
