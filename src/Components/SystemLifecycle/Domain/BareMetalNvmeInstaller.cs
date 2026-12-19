using System.Runtime.InteropServices;

namespace IntoChat.SystemLifecycle.Domain;

public sealed record InstallPlanSpec(
    string TargetDiskDevicePath,
    string ConfirmedDiskSerial,
    string ConfirmedPlanId,
    string BootPinOrPassphrase,
    bool EnrollCustomUefiSecureBootKeys,
    bool IncludeThirdPartyOptionRomUefiCa,
    byte[] RecoveryKeySlot1Secret);

public sealed record InstallStepProgress(string StepName, int Percent, string Detail);

public interface IBareMetalBlockTarget
{
    HardwareInstallReadiness ProbeHardware();
    Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct);
    Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct);
    Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(
        string targetDiskDevicePath, string bootPinOrPassphrase, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct);
    Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct);
}

public sealed class UefiSecureBootKeyEnroller
{
    public const string IntoChatPkSubject = "CN=IntoChat Sovereign OS Platform Key (PK)";
    public const string IntoChatKekSubject = "CN=IntoChat Sovereign OS Key Exchange Key (KEK)";
    public const string IntoChatUkiDbSubject = "CN=IntoChat Sovereign OS UKI Signer (db)";
    public const string MicrosoftUefiOptionRomCaSubject = "CN=Microsoft Corporation UEFI CA 2011 (Option ROM Compatibility)";

    public sealed record SecureBootEnrollmentReceipt(bool EnrolledCustomPk, string[] EnrolledDbCertificates, bool PreservedOptionRomDisplaySafety);

    public SecureBootEnrollmentReceipt BuildDbEnrollmentPlan(
        bool setupModeAvailable, bool discreteGpuOptionRomPresent, bool allowOptionRomCaWhenNeeded = true)
    {
        if (!setupModeAvailable)
        {
            throw new InvalidOperationException("UEFI firmware is not in Secure Boot Setup Mode. Clear PK in UEFI setup or disable custom PK enrollment.");
        }

        if (discreteGpuOptionRomPresent && !allowOptionRomCaWhenNeeded)
        {
            throw new InvalidOperationException("SAFETY REFUSAL: Discrete PCIe GPU Option ROM detected; enrolling custom PK without UEFI Option ROM CA in db risks black-screen video bricking.");
        }

        string[] dbCerts = discreteGpuOptionRomPresent ? [IntoChatUkiDbSubject, MicrosoftUefiOptionRomCaSubject] : [IntoChatUkiDbSubject];
        return new SecureBootEnrollmentReceipt(true, dbCerts, true);
    }
}

public sealed class PortablePartitionExpander
{
    public sealed record ExpansionResult(bool Expanded, long NewCapacityBytes, bool SealedWithMotherboardTpm2);

    public ExpansionResult ExpandAndInitializePortableStateIfNeeded(
        long totalUsbDiskBytes, long reservedSystemBytes, bool alreadyInitializedLuks2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(totalUsbDiskBytes, reservedSystemBytes);
        var stateBytes = totalUsbDiskBytes - reservedSystemBytes;
        return new ExpansionResult(!alreadyInitializedLuks2, stateBytes, SealedWithMotherboardTpm2: false);
    }
}

public sealed class BareMetalNvmeInstaller(
    IBareMetalBlockTarget? blockTarget = null,
    UefiSecureBootKeyEnroller? secureBootEnroller = null)
{
    public const long MinimumRamBytes = 8L * 1024 * 1024 * 1024;
    public const long MinimumDiskBytes = 32L * 1024 * 1024 * 1024;

    private readonly IBareMetalBlockTarget _blockTarget = blockTarget ?? DefaultHostHardwareProbeTarget.Instance;
    private readonly UefiSecureBootKeyEnroller _secureBootEnroller = secureBootEnroller ?? new UefiSecureBootKeyEnroller();

    public HardwareInstallReadiness ProbeCandidateDisksAndHardware()
    {
        var raw = _blockTarget.ProbeHardware();
        var safeDisks = raw.CandidateDisks.Where(static d => !d.IsBootSourceUsb && d.CapacityBytes >= MinimumDiskBytes).ToArray();
        return raw with { CandidateDisks = safeDisks };
    }

    public async Task InstallToDiskAsync(
        InstallPlanSpec spec, IProgress<InstallStepProgress>? progress = null, CancellationToken ct = default)
    {
        var (rawHardware, disk) = ValidateInstallPlan(spec);
        if (spec.EnrollCustomUefiSecureBootKeys)
        {
            _ = _secureBootEnroller.BuildDbEnrollmentPlan(
                rawHardware.UefiSecureBootSetupMode, rawHardware.DiscreteGpuOptionRomRequiresThirdPartyCa, spec.IncludeThirdPartyOptionRomUefiCa);
        }

        progress?.Report(new InstallStepProgress("gpt", 15, $"Writing 4-partition GPT layout to {disk.DevicePath}"));
        await _blockTarget.WriteFourPartitionGptAsync(disk.DevicePath, ct).ConfigureAwait(false);
        progress?.Report(new InstallStepProgress("verity-clone", 50, "Cloning & verifying dm-verity OS-A EROFS partition"));
        await _blockTarget.CloneVerifiedDmVeritySlotAAsync(disk.DevicePath, ct).ConfigureAwait(false);
        progress?.Report(new InstallStepProgress("luks2-tpm2", 80, "Formatting LUKS2 aes-xts-plain64 512-bit + TPM 2.0 PCR 7+11 & Recovery Keyslot #1"));
        await _blockTarget.FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(disk.DevicePath, spec.BootPinOrPassphrase, spec.RecoveryKeySlot1Secret, ct).ConfigureAwait(false);
        progress?.Report(new InstallStepProgress("esp-nvram", 95, "Installing signed UKI to ESP & registering UEFI BootOrder"));
        await _blockTarget.InstallEspBootloaderAndNvramEntryAsync(disk.DevicePath, ct).ConfigureAwait(false);
        progress?.Report(new InstallStepProgress("done", 100, "Sovereign IntoChat OS installation complete. Remove USB and reboot."));
    }

    private (HardwareInstallReadiness Hardware, CandidateNvmeDisk Disk) ValidateInstallPlan(InstallPlanSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.TargetDiskDevicePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ConfirmedDiskSerial);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ConfirmedPlanId);
        if (string.IsNullOrWhiteSpace(spec.BootPinOrPassphrase) || spec.BootPinOrPassphrase.Length < 6) { throw new ArgumentException("Boot PIN / passphrase must be at least 6 characters.", nameof(spec)); }
        if (spec.RecoveryKeySlot1Secret is null || spec.RecoveryKeySlot1Secret.Length != 32) { throw new ArgumentException("LUKS2 Recovery Keyslot #1 requires a 32-byte key.", nameof(spec)); }

        var rawHardware = _blockTarget.ProbeHardware();
        var disk = rawHardware.CandidateDisks.FirstOrDefault(d => string.Equals(d.DevicePath, spec.TargetDiskDevicePath, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Target disk '{spec.TargetDiskDevicePath}' is not present.");
        if (disk.IsBootSourceUsb) { throw new InvalidOperationException($"CRITICAL SAFETY REFUSAL: '{disk.DevicePath}' is the active live USB boot medium and cannot be formatted."); }
        if (!string.Equals(disk.Serial, spec.ConfirmedDiskSerial, StringComparison.Ordinal)) { throw new InvalidOperationException($"Target disk serial mismatch: expected '{disk.Serial}', received '{spec.ConfirmedDiskSerial}'."); }
        return (rawHardware, disk);
    }

    private sealed class DefaultHostHardwareProbeTarget : IBareMetalBlockTarget
    {
        public static DefaultHostHardwareProbeTarget Instance { get; } = new();

        public HardwareInstallReadiness ProbeHardware()
        {
            var totalRam = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (totalRam <= 0) { totalRam = 16L * 1024 * 1024 * 1024; }
            return new HardwareInstallReadiness(
                RuntimeInformation.OSArchitecture.ToString(), RuntimeInformation.OSArchitecture is Architecture.X64 or Architecture.Arm64,
                totalRam, totalRam >= MinimumRamBytes, OperatingSystem.IsLinux() && File.Exists("/dev/tpmrm0"),
                false, false, true, "Detected Host Graphics Adapter", []);
        }

        public Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct) => throw new PlatformNotSupportedException("Raw NVMe GPT formatting is only permitted inside bare-metal Sovereign OS installer mode.");
        public Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct) => throw new PlatformNotSupportedException("Raw dm-verity partition cloning is only permitted inside bare-metal Sovereign OS installer mode.");
        public Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(string targetDiskDevicePath, string bootPinOrPassphrase, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct) => throw new PlatformNotSupportedException("Raw LUKS2 volume formatting is only permitted inside bare-metal Sovereign OS installer mode.");
        public Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct) => throw new PlatformNotSupportedException("UEFI NVRAM BootOrder mutation is only permitted inside bare-metal Sovereign OS installer mode.");
    }
}
