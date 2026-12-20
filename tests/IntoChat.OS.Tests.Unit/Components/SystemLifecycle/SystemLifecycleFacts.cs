using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Release.Virtualization;
using IntoChat.OS.Host.Boot;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;
using IntoChat.SystemLifecycle.Screens;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Components.SystemLifecycle;

public sealed class SystemLifecycleFacts
{
    [Fact]
    public void Ed25519ReleaseVerifier_RejectsSignatureTamperAndSecurityEpochDowngrade()
    {
        var (priv, pub) = Ed25519ReleaseVerifier.GenerateKeyPair();
        var verifier = new Ed25519ReleaseVerifier([pub]);

        var hex64 = new string('a', 64);
        var signed = Ed25519ReleaseVerifier.SignManifest(
            new SignedOsReleaseManifest("1.2.0", SecurityEpoch: 10, "x86_64", hex64, hex64, hex64, 1024, []),
            priv);

        verifier.VerifyOrThrow(signed, minimumAcceptedSecurityEpoch: 10, expectedArchitecture: "x86_64");

        // Anti-rollback downgrade rejection (epoch 10 < minimum 11)
        var downgradeEx = Assert.Throws<InvalidOperationException>(
            () => verifier.VerifyOrThrow(signed, minimumAcceptedSecurityEpoch: 11, expectedArchitecture: "x86_64"));
        Assert.Contains("Anti-rollback", downgradeEx.Message, StringComparison.OrdinalIgnoreCase);

        // 1-bit signature tamper rejection
        var tamperedSig = (byte[])signed.Ed25519Signature.Clone();
        tamperedSig[0] ^= 0x01;
        Assert.Throws<InvalidOperationException>(
            () => verifier.VerifyOrThrow(signed with { Ed25519Signature = tamperedSig }, 10, "x86_64"));
    }

    [Fact]
    public void InactiveSlotBlockWriter_RefusesActiveSlotMountedSlotAndUserStatePartition()
    {
        var verifier = new Ed25519ReleaseVerifier();
        var badStateProbe = new CustomPartitionProbe(
            SovereignBootMode.Installed,
            OsSlot.SlotA,
            [new PartitionDescriptor("/dev/nvme0n1p4-state", InactiveSlotBlockWriter.SlotBLabel, IsMounted: false)]);

        var writer = new InactiveSlotBlockWriter(verifier, badStateProbe);
        Assert.Throws<InvalidOperationException>(writer.ResolveSafeStandbyPartition);

        var ephProbe = new CustomPartitionProbe(SovereignBootMode.Ephemeral, OsSlot.SlotA, []);
        var ephWriter = new InactiveSlotBlockWriter(verifier, ephProbe);
        Assert.Throws<InvalidOperationException>(ephWriter.ResolveSafeStandbyPartition);
    }

    [Fact]
    public void SovereignRecoveryKit_RoundTripsMasterKeyAndDetectsSingleWordChecksumError()
    {
        var originalMaster = RandomNumberGenerator.GetBytes(32);
        var kit = SovereignRecoveryKit.Generate(originalMaster);
        Assert.Equal(24, kit.TwentyFourWords.Length);

        var recovered = SovereignRecoveryKit.UnsealEscrowedMasterKey(kit.TwentyFourWords, kit.EscrowedBrainHeaderCiphertext);
        Assert.Equal(originalMaster, recovered);

        var corruptedWords = (string[])kit.TwentyFourWords.Clone();
        corruptedWords[0] = corruptedWords[0] == "alber" ? "becor" : "alber";
        Assert.Throws<CryptographicException>(
            () => SovereignRecoveryKit.UnsealEscrowedMasterKey(corruptedWords, kit.EscrowedBrainHeaderCiphertext));
    }

    [Fact]
    public void UefiSecureBootKeyEnroller_IncludesOptionRomCaWhenDiscreteGpuRequiresIt()
    {
        var enroller = new UefiSecureBootKeyEnroller();
        Assert.Throws<InvalidOperationException>(() =>
            enroller.BuildDbEnrollmentPlan(setupModeAvailable: true, discreteGpuOptionRomPresent: true, allowOptionRomCaWhenNeeded: false));

        var safePlan = enroller.BuildDbEnrollmentPlan(setupModeAvailable: true, discreteGpuOptionRomPresent: true, allowOptionRomCaWhenNeeded: true);
        Assert.True(safePlan.PreservedOptionRomDisplaySafety);
        Assert.Equal(2, safePlan.EnrolledDbCertificates.Length);
    }

    [Fact]
    public void QemuVfioPassthroughPreflight_RefusesPrimaryBootVgaAndNonVfioBoundGpus()
    {
        var fakeSysPci = Path.Combine(Path.GetTempPath(), $"intochat-pci-{Guid.NewGuid():N}");
        try
        {
            var primaryDir = Path.Combine(fakeSysPci, OperatingSystem.IsWindows() ? "0000_01_00.0" : "0000:01:00.0");
            Directory.CreateDirectory(primaryDir);
            File.WriteAllText(Path.Combine(primaryDir, "boot_vga"), "1");
            File.WriteAllText(Path.Combine(primaryDir, "driver_name"), "vfio-pci");
            Directory.CreateDirectory(Path.Combine(primaryDir, "iommu_group"));

            // Refuses primary console GPU!
            Assert.Throws<InvalidOperationException>(
                () => QemuMotherboardRunner.ValidateVfioPassthroughPreflight("01:00.0", fakeSysPci));

            var secondaryDir = Path.Combine(fakeSysPci, OperatingSystem.IsWindows() ? "0000_02_00.0" : "0000:02:00.0");
            Directory.CreateDirectory(secondaryDir);
            File.WriteAllText(Path.Combine(secondaryDir, "boot_vga"), "0");
            File.WriteAllText(Path.Combine(secondaryDir, "driver_name"), "nvidia");
            Directory.CreateDirectory(Path.Combine(secondaryDir, "iommu_group"));

            // Refuses GPU still bound to host nvidia driver!
            Assert.Throws<InvalidOperationException>(
                () => QemuMotherboardRunner.ValidateVfioPassthroughPreflight("02:00.0", fakeSysPci));

            File.WriteAllText(Path.Combine(secondaryDir, "driver_name"), "vfio-pci");
            QemuMotherboardRunner.ValidateVfioPassthroughPreflight("02:00.0", fakeSysPci);
        }
        finally
        {
            if (Directory.Exists(fakeSysPci))
            {
                Directory.Delete(fakeSysPci, recursive: true);
            }
        }
    }

    [Fact]
    public async Task OsInstallerApp_EnforcesHumanConfirmationAndRefusesAgentDiskWipe()
    {
        var brainId = new BrainId("local");
        var target = new StubBlockTarget();

        // 1. Denied human confirmation -> zero block writes!
        await using (var denyServices = new ServiceCollection()
            .AddSingleton(new BareMetalNvmeInstaller(target))
            .AddSingleton<IConfirmations>(new StubConfirmations(approve: false))
            .BuildServiceProvider())
        {
            await using var os = TestOS.Local(o =>
            {
                o.DefaultBrain = brainId;
                o.Services = denyServices;
            });
            os.Register<OsInstallerApp>();

            var owner = TestCallers.Stand(os.Edge.Person("local", "owner", brainId), Standing.Owner);
            using (os.Edge.Enter(owner))
            {
                var screen = os.Get<IScreen>(new NeuronId(brainId, "app.installer", "default"));
                await screen.Request(new OsInstallerProbeHardware());
                await screen.Request(new OsInstallerSelectDisk("/dev/nvme0n1"));
                await screen.Request(new OsInstallerGenerateRecoveryKit());
                await screen.Request(new OsInstallerAcknowledgeRecoveryKit());
                await screen.Request(new OsInstallerSetCustodyOptions("847291", EnrollCustomSecureBootKeys: false));
                await screen.Request(new OsInstallerFlashAndSeal("NVME-SN-777"));
                await os.Idle();
            }

            Assert.False(target.Formatted);
        }

        // 2. Approved human confirmation -> completes 4-partition GPT + dm-verity + LUKS2 installation!
        await using var approveServices = new ServiceCollection()
            .AddSingleton(new BareMetalNvmeInstaller(target))
            .AddSingleton<IConfirmations>(new StubConfirmations(approve: true))
            .BuildServiceProvider();

        await using var osApproved = TestOS.Local(o =>
        {
            o.DefaultBrain = brainId;
            o.Services = approveServices;
        });
        osApproved.Register<OsInstallerApp>();

        var owner2 = TestCallers.Stand(osApproved.Edge.Person("local", "owner", brainId), Standing.Owner);
        using (osApproved.Edge.Enter(owner2))
        {
            var screen = osApproved.Get<IScreen>(new NeuronId(brainId, "app.installer", "default"));
            await screen.Request(new OsInstallerProbeHardware());
            await screen.Request(new OsInstallerSelectDisk("/dev/nvme0n1"));
            await screen.Request(new OsInstallerGenerateRecoveryKit());
            await screen.Request(new OsInstallerAcknowledgeRecoveryKit());
            await screen.Request(new OsInstallerSetCustodyOptions("847291", EnrollCustomSecureBootKeys: false));
            await screen.Request(new OsInstallerFlashAndSeal("NVME-SN-777"));
            await osApproved.Idle();
        }

        Assert.True(target.Formatted);
    }

    [Fact]
    public async Task BareMetalNvmeInstaller_DualBootCoexistencePreservesExistingEspForbidsCustomPkAndRefusesInsufficientFreeSpace()
    {
        var recoveryKit = SovereignRecoveryKit.Generate();
        var dualBootDisk = new CandidateNvmeDisk(
            "/dev/nvme0n1",
            "Samsung 990 PRO 2TB",
            "NVME-DUAL-001",
            2000L << 30,
            IsBootSourceUsb: false,
            HasExistingEsp: true,
            UnallocatedBytes: 64L << 30);

        var validDualSpec = new InstallPlanSpec(
            "/dev/nvme0n1",
            "NVME-DUAL-001",
            "plan-dual-1",
            "948271",
            EnrollCustomUefiSecureBootKeys: false,
            IncludeThirdPartyOptionRomUefiCa: true,
            recoveryKit.KeyMaterial32,
            OsInstallLayoutMode.AlongsideExistingOs);

        var plan = BareMetalNvmeInstaller.BuildSecurityPlan(validDualSpec, dualBootDisk);
        Assert.False(plan.WipeDiskGpt);
        Assert.True(plan.ReuseExistingEsp);
        Assert.True(plan.EnableBootloaderAutoEntries);
        Assert.False(plan.EnrollCustomPlatformKey);

        var destructivePkSpec = validDualSpec with { EnrollCustomUefiSecureBootKeys = true };
        var pkEx = Assert.Throws<InvalidOperationException>(() => BareMetalNvmeInstaller.BuildSecurityPlan(destructivePkSpec, dualBootDisk));
        Assert.Contains("BitLocker", pkEx.Message, StringComparison.OrdinalIgnoreCase);

        var crampedDisk = dualBootDisk with { UnallocatedBytes = 16L << 30 };
        var spaceEx = Assert.Throws<InvalidOperationException>(() => BareMetalNvmeInstaller.BuildSecurityPlan(validDualSpec, crampedDisk));
        Assert.Contains("unallocated", spaceEx.Message, StringComparison.OrdinalIgnoreCase);

        var target = new StubDualBootTarget(dualBootDisk);
        var installer = new BareMetalNvmeInstaller(target);
        await installer.InstallToDiskAsync(validDualSpec, ct: TestContext.Current.CancellationToken);
        Assert.True(target.AllocatedDualBootFreeSpace);
        Assert.False(target.WipedWholeGpt);
    }

    [Fact]
    public void TrialBootCommitHostedService_CommitsAssessmentUkiWritesLoaderConfAndClearsLoaderEntryOneShot()
    {
        var espRoot = Path.Combine(Path.GetTempPath(), $"intochat-esp-commit-{Guid.NewGuid():N}");
        var efiVarsDir = Path.Combine(Path.GetTempPath(), $"intochat-efivars-{Guid.NewGuid():N}");
        try
        {
            var linuxEfi = Path.Combine(espRoot, "EFI", "Linux");
            Directory.CreateDirectory(linuxEfi);
            Directory.CreateDirectory(efiVarsDir);

            var assessmentUki = Path.Combine(linuxEfi, "intochat-b+3-0.efi");
            File.WriteAllBytes(assessmentUki, "SIGNED-UKI-SLOT-B"u8);

            var efiStore = new LinuxEfivarfsStore(efiVarsDir);
            var vendorGuid = Guid.Parse(LoaderEntryOneShotPlanner.SystemdBootVendorGuid);
            efiStore.WriteVariable(vendorGuid, LoaderEntryOneShotPlanner.LoaderEntryOneShotVariableName, "intochat-b.conf\0"u8, clearVariable: false);
            var oneShotFile = Path.Combine(efiVarsDir, $"{LoaderEntryOneShotPlanner.LoaderEntryOneShotVariableName}-{vendorGuid:D}");
            Assert.True(File.Exists(oneShotFile));

            var service = new TrialBootCommitHostedService(
                new LoaderEntryOneShotPlanner(),
                new SystemLifecycleOptions { EspMountPath = espRoot },
                efiVariables: efiStore,
                postureProbe: () => new HostBootPosture("1.2.0", SovereignBootMode.Installed, OsSlot.SlotB, new string('b', 64), true, true));

            Assert.True(service.TryCommitHealthyTrialSlot());
            Assert.False(File.Exists(assessmentUki));
            Assert.True(File.Exists(Path.Combine(linuxEfi, "intochat-b.efi")));
            Assert.False(File.Exists(oneShotFile));

            var loaderConf = File.ReadAllText(Path.Combine(espRoot, "loader", "loader.conf"));
            Assert.Contains("default intochat-b.conf", loaderConf, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(espRoot)) { Directory.Delete(espRoot, recursive: true); }
            if (Directory.Exists(efiVarsDir)) { Directory.Delete(efiVarsDir, recursive: true); }
        }
    }

    private sealed class StubDualBootTarget(CandidateNvmeDisk disk) : IBareMetalBlockTarget
    {
        public bool WipedWholeGpt { get; private set; }
        public bool AllocatedDualBootFreeSpace { get; private set; }

        public HardwareInstallReadiness ProbeHardware() => new(
            "X64", true, 32L << 30, true, true, false, false, true, "Intel Arc", [disk]);

        public Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct)
        {
            WipedWholeGpt = true;
            return Task.CompletedTask;
        }

        public Task AllocateDualBootPartitionsInFreeSpaceAsync(string targetDiskDevicePath, CancellationToken ct)
        {
            AllocatedDualBootFreeSpace = true;
            return Task.CompletedTask;
        }

        public Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct) => Task.CompletedTask;
        public Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(string targetDiskDevicePath, string bootPinOrPassphrase, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct) => Task.CompletedTask;
        public Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class CustomPartitionProbe(
        SovereignBootMode mode,
        OsSlot active,
        IReadOnlyList<PartitionDescriptor> parts) : IPartitionLayoutProbe
    {
        public SovereignBootMode CurrentBootMode => mode;
        public OsSlot ActiveSlot => active;
        public IReadOnlyList<PartitionDescriptor> ListSystemPartitions() => parts;
        public Stream OpenRawPartitionWrite(string devicePath) => Stream.Null;
        public Stream OpenRawPartitionRead(string devicePath) => Stream.Null;
    }

    private sealed class StubBlockTarget : IBareMetalBlockTarget
    {
        public bool Formatted { get; private set; }

        public HardwareInstallReadiness ProbeHardware() => new(
            "X64", true, 32L * 1024 * 1024 * 1024, true, true, true, false, true, "RTX 4090",
            [new CandidateNvmeDisk("/dev/nvme0n1", "WD Black SN850X", "NVME-SN-777", 1000L * 1024 * 1024 * 1024, IsBootSourceUsb: false)]);

        public Task WriteFourPartitionGptAsync(string targetDiskDevicePath, CancellationToken ct) => Task.CompletedTask;
        public Task CloneVerifiedDmVeritySlotAAsync(string targetDiskDevicePath, CancellationToken ct) => Task.CompletedTask;

        public Task FormatLuks2StateVolumeWithTpm2AndRecoverySlotAsync(string targetDiskDevicePath, string bootPinOrPassphrase, ReadOnlyMemory<byte> recoveryKey32, CancellationToken ct)
        {
            Formatted = true;
            return Task.CompletedTask;
        }

        public Task InstallEspBootloaderAndNvramEntryAsync(string targetDiskDevicePath, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class StubConfirmations(bool approve) : IConfirmations
    {
        public ConfirmationPolicy Policy => ConfirmationPolicy.DestructiveOnly;

        public Task<ConfirmationResult> Confirm(ConfirmationPlan plan, CancellationToken ct = default)
            => Task.FromResult(new ConfirmationResult(
                plan.Id,
                approve ? ConfirmationOutcome.Approved : ConfirmationOutcome.Denied,
                approve ? ConfirmationDenyReason.None : ConfirmationDenyReason.ByPerson,
                Skipped: false));

        public Task Resolve(string planId, bool approveAnswer, CancellationToken ct = default) => Task.CompletedTask;
    }
}
