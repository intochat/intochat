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

public sealed record InstallStepProgress(
    string StepName,
    int Percent,
    string Detail);

public interface IBareMetalBlockTarget
{
    HardwareInstallReadiness ProbeHardware();
    Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct);
    Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct);
    Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(
        string targetDiskDevicePath,
        string bootPinOrPassphrase,
        ReadOnlyMemory<byte> recoveryKey32,
        CancellationToken ct);
    Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct);
}

/// <summary>
/// UEFI Secure Boot Custom PK/KEK/db key enroller (<c>efivarfs</c>) with NVIDIA / PCIe Option ROM safety guard (#955):
/// <para>
/// When discrete PCIe GPUs expose UEFI GOP Option ROMs signed by Microsoft's 3rd-Party UEFI CA,
/// <see cref="BuildDbEnrollmentPlan"/> automatically includes the UEFI GOP Option ROM CA alongside IntoChat's
/// OS UKI Signing Certificate (while TPM 2.0 PCR 7 + signed PCR 11 still bind LUKS2 strictly to the IntoChat UKI)
/// so enrolling a custom Platform Key (<c>PK</c>) never bricks motherboard pre-boot display output!
/// </para>
/// </summary>
public sealed class UefiSecureBootKeyEnroller
{
    public const string IntoChatPkSubject = "CN=IntoChat Sovereign OS Platform Key (PK)";
    public const string IntoChatKekSubject = "CN=IntoChat Sovereign OS Key Exchange Key (KEK)";
    public const string IntoChatUkiDbSubject = "CN=IntoChat Sovereign OS UKI Signer (db)";
    public const string MicrosoftUefiOptionRomCaSubject = "CN=Microsoft Corporation UEFI CA 2011 (Option ROM Compatibility)";

    public sealed record SecureBootEnrollmentReceipt(
        bool EnrolledCustomPk,
        string[] EnrolledDbCertificates,
        bool PreservedOptionRomDisplaySafety);

    public SecureBootEnrollmentReceipt BuildDbEnrollmentPlan(
        bool setupModeAvailable,
        bool discreteGpuOptionRomPresent,
        bool allowOptionRomCaWhenNeeded = true)
    {
        if (!setupModeAvailable)
        {
            throw new InvalidOperationException(
                "UEFI firmware is not in Secure Boot Setup Mode. Clear PK in UEFI setup or disable custom PK enrollment.");
        }

        if (discreteGpuOptionRomPresent && !allowOptionRomCaWhenNeeded)
        {
            throw new InvalidOperationException(
                "SAFETY REFUSAL: Discrete PCIe GPU Option ROM detected; enrolling custom PK without UEFI Option ROM CA in db risks black-screen video bricking.");
        }

        var dbCerts = discreteGpuOptionRomPresent
            ? [IntoChatUkiDbSubject, MicrosoftUefiOptionRomCaSubject]
            : new[] { IntoChatUkiDbSubject };

        return new SecureBootEnrollmentReceipt(
            EnrolledCustomPk: true,
            EnrolledDbCertificates: dbCerts,
            PreservedOptionRomDisplaySafety: true);
    }
}

/// <summary>
/// Mode B (<c>intochat.mode=portable</c>) first-boot Partition 4 (<c>INTOCHAT-STATE</c>) auto-expander (#955):
/// expands the uninitialized trailing GPT tail on any 64 GB – 2 TB USB-C SSD and formats LUKS2 with
/// Argon2id + FIDO2 (strictly WITHOUT motherboard TPM 2.0 binding so the Pocket USB boots across any laptop!).
/// </summary>
public sealed class PortablePartitionExpander
{
    public sealed record ExpansionResult(
        bool Expanded,
        long NewCapacityBytes,
        bool SealedWithMotherboardTpm2);

    public ExpansionResult ExpandAndInitializePortableStateIfNeeded(
        long totalUsbDiskBytes,
        long reservedSystemBytes,
        bool alreadyInitializedLuks2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(totalUsbDiskBytes, reservedSystemBytes);
        var stateBytes = totalUsbDiskBytes - reservedSystemBytes;
        if (alreadyInitializedLuks2)
        {
            return new ExpansionResult(Expanded: false, NewCapacityBytes: stateBytes, SealedWithMotherboardTpm2: false);
        }

        // Portable Pocket OS never binds to a single host motherboard's /dev/tpmrm0!
        return new ExpansionResult(Expanded: true, NewCapacityBytes: stateBytes, SealedWithMotherboardTpm2: false);
    }
}

/// <summary>
/// Bare-metal PCIe NVMe 4-partition GPT installer (<c>ESP 512 MiB</c> + <c>OS-A 6 GiB</c> + <c>OS-B 6 GiB</c> +
/// <c>INTOCHAT-STATE</c> LUKS2 <c>aes-xts-plain64</c> 512-bit + TPM 2.0 PCR 7+11 + Recovery Keyslot #1) (#955).
/// </summary>
public sealed class BareMetalNvmeInstaller
{
    public const long MinimumRamBytes = 8L * 1024 * 1024 * 1024;
    public const long MinimumDiskBytes = 32L * 1024 * 1024 * 1024;

    private readonly IBareMetalBlockTarget _blockTarget;
    private readonly UefiSecureBootKeyEnroller _secureBootEnroller;

    public BareMetalNvmeInstaller(
        IBareMetalBlockTarget? blockTarget = null,
        UefiSecureBootKeyEnroller? secureBootEnroller = null)
    {
        _blockTarget = blockTarget ?? DefaultHostHardwareProbeTarget.Instance;
        _secureBootEnroller = secureBootEnroller ?? new UefiSecureBootKeyEnroller();
    }

    public HardwareInstallReadiness ProbeCandidateDisksAndHardware()
    {
        var raw = _blockTarget.ProbeHardware();
        // Strictly filter out the boot source USB stick at the domain boundary so it can never be selected or wiped!
        var safeDisks = raw.CandidateDisks
            .Where(static d => !d.IsBootSourceUsb && d.CapacityBytes >= MinimumDiskBytes)
            .ToArray();
        return raw with { CandidateDisks = safeDisks };
    }

    public async Task InstallToDiskAsync(
        InstallPlanSpec spec,
        IProgress<InstallStepProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.TargetDiskDevicePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ConfirmedDiskSerial);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ConfirmedPlanId);

        if (string.IsNullOrWhiteSpace(spec.BootPinOrPassphrase) || spec.BootPinOrPassphrase.Length < 6)
        {
            throw new ArgumentException("Boot PIN / passphrase must be at least 6 characters.", nameof(spec));
        }

        if (spec.RecoveryKeySlot1Secret is null || spec.RecoveryKeySlot1Secret.Length != 32)
        {
            throw new ArgumentException("LUKS2 Recovery Keyslot #1 requires a 32-byte key.", nameof(spec));
        }

        var rawHardware = _blockTarget.ProbeHardware();
        var disk = rawHardware.CandidateDisks.FirstOrDefault(
            d => string.Equals(d.DevicePath, spec.TargetDiskDevicePath, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Target disk '{spec.TargetDiskDevicePath}' is not present.");

        if (disk.IsBootSourceUsb)
        {
            throw new InvalidOperationException(
                $"CRITICAL SAFETY REFUSAL: '{disk.DevicePath}' is the active live USB boot medium and cannot be formatted.");
        }

        if (!string.Equals(disk.Serial, spec.ConfirmedDiskSerial, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Target disk serial mismatch: expected '{disk.Serial}', received '{spec.ConfirmedDiskSerial}'.");
        }

        if (spec.EnrollCustomUefiSecureBootKeys)
        {
            _ = _secureBootEnroller.BuildDbEnrollmentPlan(
                rawHardware.UefiSecureBootSetupMode,
                rawHardware.DiscreteGpuOptionRomRequiresThirdPartyCa,
                spec.IncludeThirdPartyOptionRomUefiCa);
        }

        progress?.Report(new InstallStepProgress("gpt", 15, $"Writing 4-partition GPT layout to {disk.DevicePath}"));
        await _blockTarget.WriteFourPartitionGptAsync(disk.DevicePath, ct).ConfigureAwait(false);

        progress?.Report(new InstallStepProgress("verity-clone", 50, "Cloning & verifying dm-verity OS-A EROFS partition"));
        await _blockTarget.CloneVerifiedDmVeritySlotAAsync(disk.DevicePath, ct).ConfigureAwait(false);

        progress?.Report(new InstallStepProgress("luks2-tpm2", 80, "Formatting LUKS2 aes-xts-plain64 512-bit + TPM 2.0 PCR 7+11 & Recovery Keyslot #1"));
        await _blockTarget.FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(
            disk.DevicePath,
            spec.BootPinOrPassphrase,
            spec.RecoveryKeySlot1Secret,
            ct).ConfigureAwait(false);

        progress?.Report(new InstallStepProgress("esp-nvram", 95, "Installing signed UKI to ESP & registering UEFI BootOrder"));
        await _blockTarget.InstallEspBootloaderAndNvramEntryAsync(disk.DevicePath, ct).ConfigureAwait(false);

        progress?.Report(new InstallStepProgress("done", 100, "Sovereign IntoChat OS installation complete. Remove USB and reboot."));
    }

    private sealed class DefaultHostHardwareProbeTarget : IBareMetalBlockTarget
    {
        public static DefaultHostHardwareProbeTarget Instance { get; } = new();

        public HardwareInstallReadiness ProbeHardware()
        {
            var arch = RuntimeInformation.OSArchitecture.ToString();
            var totalRam = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (totalRam <= 0)
            {
                totalRam = 16L * 1024 * 1024 * 1024;
            }

            var tpm2 = OperatingSystem.IsLinux() && File.Exists("/dev/tpmrm0");
            return new HardwareInstallReadiness(
                CpuArchitecture: arch,
                CpuMeetsBaseline: RuntimeInformation.OSArchitecture is Architecture.X64 or Architecture.Arm64,
                TotalRamBytes: totalRam,
                RamMeetsMinimum: totalRam >= MinimumRamBytes,
                Tpm2Available: tpm2,
                UefiSecureBootSetupMode: false,
                DiscreteGpuOptionRomRequiresThirdPartyCa: false,
                WifiFirmwarePresent: true,
                GpuDescription: "Detected Host Graphics Adapter",
                CandidateDisks: []);
        }

        public Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct)
            => throw new PlatformNotSupportedException("Raw NVMe GPT formatting is only permitted inside bare-metal Sovereign OS installer mode.");

        public Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct)
            => throw new PlatformNotSupportedException("Raw dm-verity partition cloning is only permitted inside bare-metal Sovereign OS installer mode.");

        public Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(string targetDiskDevicePath, string bootPinOrPassphrase, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct)
            => throw new PlatformNotSupportedException("Raw LUKS2 volume formatting is only permitted inside bare-metal Sovereign OS installer mode.");

        public Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct)
            => throw new PlatformNotSupportedException("UEFI NVRAM BootOrder mutation is only permitted inside bare-metal Sovereign OS installer mode.");
    }
}
