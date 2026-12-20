using DigitalBrain;
using IntoChat.SystemLifecycle.Domain;

namespace IntoChat.SystemLifecycle.Screens;

[Signal("installer.open")]
public sealed record OsInstallerOpen : Signal;

[Signal("installer.probe-hardware")]
public sealed record OsInstallerProbeHardware : Signal;

[Signal("installer.select-disk")]
public sealed record OsInstallerSelectDisk(string DevicePath = "") : Signal;

[Signal("installer.generate-recovery-kit")]
public sealed record OsInstallerGenerateRecoveryKit : Signal;

[Signal("installer.acknowledge-recovery-kit")]
public sealed record OsInstallerAcknowledgeRecoveryKit : Signal;

[Signal("installer.select-layout-mode")]
public sealed record OsInstallerSelectLayoutMode(OsInstallLayoutMode LayoutMode = OsInstallLayoutMode.WholeDiskAppliance) : Signal;

[Signal("installer.set-custody-options")]
public sealed record OsInstallerSetCustodyOptions(
    string BootPin = "",
    bool EnrollCustomSecureBootKeys = false,
    bool IncludeOptionRomCa = true,
    OsInstallLayoutMode LayoutMode = OsInstallLayoutMode.WholeDiskAppliance) : Signal;

[Signal("installer.flash-and-seal")]
public sealed record OsInstallerFlashAndSeal(string TypedDiskSerial = "") : Signal;

public sealed record OsInstallerState(
    OsInstallPhase Phase,
    HardwareInstallReadiness? Readiness,
    string? SelectedDiskPath,
    string? SelectedDiskSerial,
    bool EnrollCustomSecureBootKeys,
    bool IncludeOptionRomUefiCa,
    bool BootPinConfigured,
    string? TransientRecoveryPaperCode,
    bool RecoveryKitAcknowledgedAndScrubbed,
    int ProgressPercent,
    string StatusMessage,
    string? ErrorMessage,
    OsInstallLayoutMode LayoutMode = OsInstallLayoutMode.WholeDiskAppliance)
{
    public OsInstallerState()
        : this(
            OsInstallPhase.HardwareAudit,
            null,
            null,
            null,
            false,
            true,
            false,
            null,
            false,
            0,
            "Step 1 of 3 · Probe hardware & NVMe readiness",
            null)
    {
    }
}
