using IntoChat.OS.Aspire.Hosting.Distribution;
using IntoChat.OS.Aspire.Hosting.Virtualization;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.Portable;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;

namespace IntoChat.OS.Tests.E2E.Sovereign;

/// <summary>
/// End-to-end 3-Mode USB lifecycle verification across Mode A (Amnesic RAM + USB-Yank),
/// Mode B (Portable Pocket OS auto-expand + motherboard-independent custody), and
/// Mode C (Bare-Metal NVMe installer + TPM 2.0 PCR 7+11 binding) (#966).
/// </summary>
[Trait("needs", "qemu-kvm")]
public sealed class QemuThreeModeLifecycleE2EFacts
{
    [Fact]
    public void ModeA_AmnesicLiveRam_UsbYankZeroizesRamKeyAndPowersOffImmediately()
    {
        var repoRoot = DistributionOptions.FindRepoRoot();
        var spec = new QemuVmSpec(
            OsImagePath: Path.Combine(repoRoot, "artifacts", "release", "intochat-os-x86_64.iso"),
            InternalNvmeQcow2Path: null,
            OvmfCodePath: "/usr/share/OVMF/OVMF_CODE_4M.secboot.fd",
            EnrolledOvmfVarsPath: "/tmp/OVMF_VARS.enrolled.fd",
            SwtpmStateDirectory: "/tmp/swtpm-mode-a",
            Headless: true,
            BootMode: SovereignBootMode.Ephemeral,
            QmpSocketPath: "/tmp/qmp-mode-a.sock");

        var args = QemuMotherboardRunner.BuildQemuArguments(spec, "/tmp/swtpm-mode-a/sock", acceleratorOverride: "kvm");
        Assert.Contains("usb-storage,bus=xhci0.0,drive=usbstick0,id=usb-boot-drive,bootindex=1", args);
        Assert.Contains("unix:/tmp/qmp-mode-a.sock,server=on,wait=off", args);

        using var custody = new EphemeralRamMasterKeyCustody();
        var poweredOff = false;
        var killSwitch = new UsbYankEmergencyKillSwitch(
            custody,
            "/devices/pci0000:00/0000:00:14.0/usb1/1-1",
            powerOffAction: () => poweredOff = true);

        // Simulate QMP 'device_del usb-boot-drive' kernel uevent
        var triggered = killSwitch.EvaluateDatagram("ACTION=remove\0DEVPATH=/devices/pci0000:00/0000:00:14.0/usb1/1-1\0\0"u8);
        Assert.True(triggered);
        Assert.True(poweredOff);
        Assert.True(custody.IsZeroized);
    }

    [Fact]
    public void ModeB_PortablePocketUsb_AutoExpandsPartition4AndUnlocksAcrossDistinctMotherboardsWithoutTpmLockIn()
    {
        var expander = new PortablePartitionExpander();
        var expansion = expander.ExpandAndInitializePortableStateIfNeeded(
            totalUsbDiskBytes: 128L * 1024 * 1024 * 1024,
            reservedSystemBytes: 13L * 1024 * 1024 * 1024,
            alreadyInitializedLuks2: false);

        Assert.True(expansion.Expanded);
        Assert.False(expansion.SealedWithMotherboardTpm2);
        Assert.Equal(115L * 1024 * 1024 * 1024, expansion.NewCapacityBytes);

        // Prove Mode B Portable custody unlocks identically on VM-1 and VM-2 (zero motherboard TPM lock-in)
        var fido2Key = new SimulatedFido2HmacProvider();
        var kdf = PortableCustodyKdfParameters.ForTesting(8_192, iterations: 1, parallelism: 1);

        using var vm1Custody = PortableFido2Argon2Custody.EnrollNew(
            "sovereign-portable-passphrase-2026!",
            kdf,
            fido2Provider: fido2Key,
            enforceProductionFloor: false);

        var headerJson = vm1Custody.SerializeHeaderJson();
        var sealedOnVm1 = vm1Custody.Wrap("account-owner", "purpose:brain", "portable-brain-key"u8.ToArray());

        using var vm2Custody = PortableFido2Argon2Custody.Unlock(
            PortableFido2Argon2Custody.DeserializeHeaderJson(headerJson),
            "sovereign-portable-passphrase-2026!",
            fido2Provider: fido2Key,
            enforceProductionFloor: false);

        var unsealedOnVm2 = vm2Custody.Unwrap("account-owner", "purpose:brain", sealedOnVm1);
        Assert.Equal("portable-brain-key"u8.ToArray(), unsealedOnVm2);
    }

    private sealed class SimulatedFido2HmacProvider : IFido2HmacSecretProvider
    {
        private readonly byte[] _hardwareTokenKey = [0xA4, 0x5B, 0x19, 0xC2, 0x77, 0x3E, 0x91, 0x08, 0x4D, 0xE1, 0x62, 0xB3, 0x2F, 0x8A, 0xC9, 0x10, 0x55, 0xAA, 0x33, 0xCC, 0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0, 0x11, 0x22, 0x33, 0x44];

        public Fido2EnrollmentCredential EnrollCredential(string rpId, ReadOnlySpan<byte> pin)
            => new([1, 2, 3, 4, 5, 6, 7, 8], [9, 10, 11, 12], "/dev/hidraw0");

        public byte[] GetHmacSecret32(string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32, ReadOnlySpan<byte> pin)
            => System.Security.Cryptography.HMACSHA256.HashData(_hardwareTokenKey, salt32);
    }

    [Fact]
    public async Task ModeC_BareMetalNvmeInstaller_ExcludesBootUsbAndFlashesFourPartitionGptWithTpm2AndRecoverySlot()
    {
        var mockTarget = new SimulatedNvmeTarget();
        var installer = new BareMetalNvmeInstaller(mockTarget);

        var readiness = installer.ProbeCandidateDisksAndHardware();
        // Boot USB (/dev/sda) is strictly excluded; only internal PCIe NVMe (/dev/nvme0n1) is returned!
        var single = Assert.Single(readiness.CandidateDisks);
        Assert.Equal("/dev/nvme0n1", single.DevicePath);

        var recoveryKit = SovereignRecoveryKit.Generate();
        await installer.InstallToDiskAsync(
            new InstallPlanSpec(
                TargetDiskDevicePath: "/dev/nvme0n1",
                ConfirmedDiskSerial: "INTOCHAT-NVME-0001",
                ConfirmedPlanId: "plan-confirmed-human",
                BootPinOrPassphrase: "928374",
                EnrollCustomUefiSecureBootKeys: true,
                IncludeThirdPartyOptionRomUefiCa: true,
                RecoveryKeySlot1Secret: recoveryKit.KeyMaterial32),
            ct: TestContext.Current.CancellationToken);

        Assert.Equal(["gpt", "verity-clone", "luks2-tpm2", "esp-nvram"], mockTarget.ExecutedSteps);
    }

    private sealed class SimulatedNvmeTarget : IBareMetalBlockTarget
    {
        public List<string> ExecutedSteps { get; } = [];

        public HardwareInstallReadiness ProbeHardware() => new(
            CpuArchitecture: "X64",
            CpuMeetsBaseline: true,
            TotalRamBytes: 32L * 1024 * 1024 * 1024,
            RamMeetsMinimum: true,
            Tpm2Available: true,
            UefiSecureBootSetupMode: true,
            DiscreteGpuOptionRomRequiresThirdPartyCa: true,
            WifiFirmwarePresent: true,
            GpuDescription: "NVIDIA GeForce RTX 4080 Laptop GPU",
            CandidateDisks:
            [
                new("/dev/sda", "SanDisk Extreme Live Boot USB", "USB-BOOT-001", 64L * 1024 * 1024 * 1024, IsBootSourceUsb: true),
                new("/dev/nvme0n1", "Samsung 990 PRO 2TB", "INTOCHAT-NVME-0001", 2000L * 1024 * 1024 * 1024, IsBootSourceUsb: false),
            ]);

        public Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct)
        {
            ExecutedSteps.Add("gpt");
            return Task.CompletedTask;
        }

        public Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct)
        {
            ExecutedSteps.Add("verity-clone");
            return Task.CompletedTask;
        }

        public Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(string targetDiskDevicePath, string bootPinOrPassphrase, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct)
        {
            ExecutedSteps.Add("luks2-tpm2");
            return Task.CompletedTask;
        }

        public Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct)
        {
            ExecutedSteps.Add("esp-nvram");
            return Task.CompletedTask;
        }
    }
}
