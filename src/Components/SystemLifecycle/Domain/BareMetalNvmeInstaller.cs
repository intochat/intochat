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

public sealed class BareMetalNvmeInstaller(
    IBareMetalBlockTarget? blockTarget = null,
    UefiSecureBootKeyEnroller? secureBootEnroller = null)
{
    public const long MinimumRamBytes = 8L * 1024 * 1024 * 1024;
    public const long MinimumDiskBytes = 32L * 1024 * 1024 * 1024;

    private readonly IBareMetalBlockTarget _blockTarget = blockTarget ?? new LinuxBareMetalBlockTarget();
    private readonly UefiSecureBootKeyEnroller _secureBootEnroller = secureBootEnroller ?? new UefiSecureBootKeyEnroller();

    public static HardwareInstallReadiness ProbeDefaultHostHardware()
        => DefaultHostHardwareProbeTarget.Instance.ProbeHardware();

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
                var totalBytes = sectors * 512L;
                var (hasPartitions, allocatedBytes) = ProbeAllocatedPartitions(dir, name);
                list.Add(new CandidateNvmeDisk(
                    $"/dev/{name}",
                    model,
                    serial,
                    totalBytes,
                    IsBootSourceUsb: removable,
                    HasExistingEsp: hasPartitions,
                    UnallocatedBytes: Math.Max(0L, totalBytes - allocatedBytes)));
            }

            return [.. list];
        }

        private static (bool HasPartitions, long AllocatedBytes) ProbeAllocatedPartitions(string diskSysDir, string diskName)
        {
            long allocatedSectors = 0;
            var partCount = 0;
            foreach (var partDir in Directory.EnumerateDirectories(diskSysDir, $"{diskName}p*"))
            {
                var szPath = Path.Combine(partDir, "size");
                if (File.Exists(szPath) && long.TryParse(File.ReadAllText(szPath).Trim(), out var partSectors) && partSectors > 0)
                {
                    partCount++;
                    allocatedSectors += partSectors;
                }
            }

            return (partCount > 0, allocatedSectors * 512L);
        }

        private static string? ReadSysfsTrimmed(string path)
            => File.Exists(path) ? File.ReadAllText(path).Trim() : null;

        public Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct) => throw new PlatformNotSupportedException("Raw NVMe GPT formatting requires systemd-repart inside bare-metal Sovereign OS installer mode.");
        public Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct) => throw new PlatformNotSupportedException("Raw dm-verity partition cloning is only permitted inside bare-metal Sovereign OS installer mode.");
        public Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(string targetDiskDevicePath, string bootPinOrPassphrase, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct) => throw new PlatformNotSupportedException("Raw LUKS2 volume formatting is only permitted inside bare-metal Sovereign OS installer mode.");
        public Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct) => throw new PlatformNotSupportedException("UEFI NVRAM BootOrder mutation is only permitted inside bare-metal Sovereign OS installer mode.");
    }
}
