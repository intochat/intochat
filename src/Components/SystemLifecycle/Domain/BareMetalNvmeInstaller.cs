using System.Runtime.InteropServices;

namespace IntoChat.SystemLifecycle.Domain;

public sealed record InstallPlanSpec(
    string TargetDiskDevicePath,
    string ConfirmedDiskSerial,
    string ConfirmedPlanId,
    string BootPinOrPassphrase,
    bool EnrollCustomUefiSecureBootKeys,
    bool IncludeThirdPartyOptionRomUefiCa,
    byte[] RecoveryKeySlot1Secret,
    OsInstallLayoutMode LayoutMode = OsInstallLayoutMode.WholeDiskAppliance);

public sealed record InstallSecurityPlan(
    OsInstallLayoutMode LayoutMode,
    bool WipeDiskGpt,
    bool ReuseExistingEsp,
    bool EnableBootloaderAutoEntries,
    bool EnrollCustomPlatformKey);

public sealed record InstallStepProgress(string StepName, int Percent, string Detail);

public interface IBareMetalBlockTarget
{
    HardwareInstallReadiness ProbeHardware();
    Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct);
    Task AllocateDualBootPartitionsInFreeSpaceAsync(string targetDiskDevicePath, CancellationToken ct)
        => throw new PlatformNotSupportedException("Dual-boot partition allocation requires systemd-repart on bare-metal Sovereign OS.");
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

    public static InstallSecurityPlan BuildSecurityPlan(InstallPlanSpec spec, CandidateNvmeDisk disk)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(disk);

        PlatformLifecycleRules.Enforce(
            "BuildInstallSecurityPlan",
            PlatformLifecycleRules.NotLiveBootUsbMedium(disk),
            PlatformLifecycleRules.SerialMatchesConfirmedTarget(disk.Serial, spec.ConfirmedDiskSerial),
            PlatformLifecycleRules.DualBootHasSharedEspAndFreeSpace(spec.LayoutMode, disk.HasExistingEsp, disk.UnallocatedBytes, MinimumDiskBytes),
            PlatformLifecycleRules.DualBootForbidsDestructiveCustomPk(spec.LayoutMode, spec.EnrollCustomUefiSecureBootKeys));

        return spec.LayoutMode == OsInstallLayoutMode.AlongsideExistingOs
            ? new InstallSecurityPlan(
                OsInstallLayoutMode.AlongsideExistingOs,
                WipeDiskGpt: false,
                ReuseExistingEsp: true,
                EnableBootloaderAutoEntries: true,
                EnrollCustomPlatformKey: false)
            : new InstallSecurityPlan(
                OsInstallLayoutMode.WholeDiskAppliance,
                WipeDiskGpt: true,
                ReuseExistingEsp: false,
                EnableBootloaderAutoEntries: false,
                EnrollCustomPlatformKey: spec.EnrollCustomUefiSecureBootKeys);
    }

    public async Task InstallToDiskAsync(
        InstallPlanSpec spec, IProgress<InstallStepProgress>? progress = null, CancellationToken ct = default)
    {
        var (rawHardware, disk, securityPlan) = ValidateInstallPlan(spec);
        if (securityPlan.EnrollCustomPlatformKey)
        {
            _ = _secureBootEnroller.BuildDbEnrollmentPlan(
                rawHardware.UefiSecureBootSetupMode, rawHardware.DiscreteGpuOptionRomRequiresThirdPartyCa, spec.IncludeThirdPartyOptionRomUefiCa);
        }

        if (securityPlan.WipeDiskGpt)
        {
            progress?.Report(new InstallStepProgress("gpt", 15, $"Writing 4-partition GPT layout to {disk.DevicePath}"));
            await _blockTarget.WriteFourPartitionGptAsync(disk.DevicePath, ct).ConfigureAwait(false);
        }
        else
        {
            progress?.Report(new InstallStepProgress("repart-coexist", 15, $"Allocating IntoChat OS A/B + LUKS2 partitions in free space on {disk.DevicePath} (preserving existing ESP & Windows volumes)"));
            await _blockTarget.AllocateDualBootPartitionsInFreeSpaceAsync(disk.DevicePath, ct).ConfigureAwait(false);
        }

        progress?.Report(new InstallStepProgress("verity-clone", 50, "Cloning & verifying dm-verity OS-A EROFS partition"));
        await _blockTarget.CloneVerifiedDmVeritySlotAAsync(disk.DevicePath, ct).ConfigureAwait(false);
        progress?.Report(new InstallStepProgress("luks2-tpm2", 80, "Formatting LUKS2 aes-xts-plain64 512-bit + TPM 2.0 PCR 7+11 & Recovery Keyslot #1"));
        await _blockTarget.FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(disk.DevicePath, spec.BootPinOrPassphrase, spec.RecoveryKeySlot1Secret, ct).ConfigureAwait(false);
        progress?.Report(new InstallStepProgress("esp-nvram", 95, "Installing signed UKI to ESP & registering UEFI BootOrder"));
        await _blockTarget.InstallEspBootloaderAndNvramEntryAsync(disk.DevicePath, ct).ConfigureAwait(false);
        progress?.Report(new InstallStepProgress("done", 100, "Sovereign IntoChat OS installation complete. Remove USB and reboot."));
    }

    private (HardwareInstallReadiness Hardware, CandidateNvmeDisk Disk, InstallSecurityPlan SecurityPlan) ValidateInstallPlan(InstallPlanSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.TargetDiskDevicePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ConfirmedDiskSerial);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ConfirmedPlanId);
        if (string.IsNullOrWhiteSpace(spec.BootPinOrPassphrase) || spec.BootPinOrPassphrase.Length < 6)
        {
            throw new ArgumentException("Boot PIN / passphrase must be at least 6 characters.", nameof(spec));
        }

        if (spec.RecoveryKeySlot1Secret is not { Length: 32 })
        {
            throw new ArgumentException("LUKS2 Recovery Keyslot #1 requires a 32-byte key.", nameof(spec));
        }

        var rawHardware = _blockTarget.ProbeHardware();
        var disk = rawHardware.CandidateDisks.FirstOrDefault(d => string.Equals(d.DevicePath, spec.TargetDiskDevicePath, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Target disk '{spec.TargetDiskDevicePath}' is not present.");

        var securityPlan = BuildSecurityPlan(spec, disk);
        return (rawHardware, disk, securityPlan);
    }

    private sealed class DefaultHostHardwareProbeTarget : IBareMetalBlockTarget
    {
        public static DefaultHostHardwareProbeTarget Instance { get; } = new();

        public HardwareInstallReadiness ProbeHardware()
        {
            var totalRam = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (totalRam <= 0) { totalRam = 16L * 1024 * 1024 * 1024; }
            var candidates = OperatingSystem.IsLinux() ? ProbeLinuxSysfsBlockDevices() : [];
            return new HardwareInstallReadiness(
                RuntimeInformation.OSArchitecture.ToString(),
                RuntimeInformation.OSArchitecture is Architecture.X64 or Architecture.Arm64,
                totalRam,
                totalRam >= MinimumRamBytes,
                OperatingSystem.IsLinux() && File.Exists("/dev/tpmrm0"),
                OperatingSystem.IsLinux() && ProbeUefiSetupMode(),
                false,
                OperatingSystem.IsLinux() && Directory.Exists("/sys/class/net"),
                "Detected Host Graphics Adapter",
                candidates);
        }

        private static bool ProbeUefiSetupMode()
        {
            const string efivars = "/sys/firmware/efi/efivars";
            if (!Directory.Exists(efivars)) { return false; }
            var match = Directory.EnumerateFiles(efivars, "SetupMode-*").FirstOrDefault();
            if (match is null) { return false; }
            try
            {
                var bytes = File.ReadAllBytes(match);
                return bytes.Length >= 5 && bytes[4] == 1;
            }
            catch (IOException) { return false; }
        }

        private static CandidateNvmeDisk[] ProbeLinuxSysfsBlockDevices()
        {
            const string sysBlock = "/sys/class/block";
            if (!Directory.Exists(sysBlock)) { return []; }
            var list = new List<CandidateNvmeDisk>();
            foreach (var dir in Directory.EnumerateDirectories(sysBlock, "nvme*n*"))
            {
                var name = Path.GetFileName(dir);
                if (name.Contains('p', StringComparison.Ordinal)) { continue; }
                var sizeSectorsPath = Path.Combine(dir, "size");
                if (!File.Exists(sizeSectorsPath) || !long.TryParse(File.ReadAllText(sizeSectorsPath).Trim(), out var sectors)) { continue; }
                var model = ReadSysfsTrimmed(Path.Combine(dir, "device", "model")) ?? "PCIe NVMe SSD";
                var serial = ReadSysfsTrimmed(Path.Combine(dir, "device", "serial")) ?? name;
                var removable = ReadSysfsTrimmed(Path.Combine(dir, "removable")) == "1";
                list.Add(new CandidateNvmeDisk($"/dev/{name}", model, serial, sectors * 512L, IsBootSourceUsb: removable));
            }

            return [.. list];
        }

        private static string? ReadSysfsTrimmed(string path)
            => File.Exists(path) ? File.ReadAllText(path).Trim() : null;

        public Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct) => throw new PlatformNotSupportedException("Raw NVMe GPT formatting requires systemd-repart inside bare-metal Sovereign OS installer mode.");
        public Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct) => throw new PlatformNotSupportedException("Raw dm-verity partition cloning is only permitted inside bare-metal Sovereign OS installer mode.");
        public Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(string targetDiskDevicePath, string bootPinOrPassphrase, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct) => throw new PlatformNotSupportedException("Raw LUKS2 volume formatting is only permitted inside bare-metal Sovereign OS installer mode.");
        public Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct) => throw new PlatformNotSupportedException("UEFI NVRAM BootOrder mutation is only permitted inside bare-metal Sovereign OS installer mode.");
    }
}
