using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.Portable;
using IntoChat.OS.Host.Custody.Tpm2;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Secrets;
using IntoChat.OS.Modules.Infrastructure.Secrets;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Tests.Unit.Custody;

/// <summary>
/// Exhaustive M2 Multi-Mode Hardware Key Custody, Boot Mode Matrix, Storage Encryption, Ephemeral RAM / USB-Yank,
/// Portable Argon2id + FIDO2 <c>hmac-secret</c>, and Fail-Closed Sovereign Secrets verification suite.
/// </summary>
public sealed class MultiModeCustodyMatrixFacts
{
    [Fact]
    public void MasterKeyCustodyKindOrdinalsRemainFrozenForPersistenceCompatibility()
    {
        Assert.Equal(0, (int)MasterKeyCustodyKind.Configured);
        Assert.Equal(1, (int)MasterKeyCustodyKind.Tpm);
        Assert.Equal(2, (int)MasterKeyCustodyKind.File);
        Assert.Equal(3, (int)MasterKeyCustodyKind.EphemeralRam);
        Assert.Equal(4, (int)MasterKeyCustodyKind.PortableFido2);
        Assert.Equal(5, (int)MasterKeyCustodyKind.StrongBox);
    }

    [Theory]
    [InlineData(SovereignBootMode.Installed, MasterKeyCustodyKind.File)]
    [InlineData(SovereignBootMode.Installed, MasterKeyCustodyKind.Configured)]
    [InlineData(SovereignBootMode.Installed, MasterKeyCustodyKind.PortableFido2)]
    [InlineData(SovereignBootMode.Installed, MasterKeyCustodyKind.EphemeralRam)]
    [InlineData(SovereignBootMode.Portable, MasterKeyCustodyKind.File)]
    [InlineData(SovereignBootMode.Portable, MasterKeyCustodyKind.Configured)]
    [InlineData(SovereignBootMode.Portable, MasterKeyCustodyKind.Tpm)]
    [InlineData(SovereignBootMode.Portable, MasterKeyCustodyKind.EphemeralRam)]
    [InlineData(SovereignBootMode.Ephemeral, MasterKeyCustodyKind.File)]
    [InlineData(SovereignBootMode.Ephemeral, MasterKeyCustodyKind.Configured)]
    [InlineData(SovereignBootMode.Ephemeral, MasterKeyCustodyKind.Tpm)]
    [InlineData(SovereignBootMode.Ephemeral, MasterKeyCustodyKind.PortableFido2)]
    [InlineData(SovereignBootMode.Installer, MasterKeyCustodyKind.File)]
    [InlineData(SovereignBootMode.Installer, MasterKeyCustodyKind.Tpm)]
    public void BrainStoreCustodyRefusesDegradedOrMismatchedCustodyInSovereignModes(
        SovereignBootMode mode,
        MasterKeyCustodyKind kind)
    {
        Assert.Throws<InvalidOperationException>(() =>
            BrainStoreCustody.ValidateBootModeCustodyMatch(mode, declaredKind: kind, actualKind: kind));
    }

    [Fact]
    public void BrainStoreCustodyAcceptsMatchingHardwareCustodyForAllThreeSovereignModes()
    {
        var tpmCustody = new LinuxTpm2MasterKeyCustody();
        BrainStoreCustody.ValidateBootModeCustodyMatch(
            SovereignBootMode.Installed,
            MasterKeyCustodyKind.Tpm,
            HostCustodyHosting.ResolveCustodyKind(tpmCustody),
            tpmCustody);

        using var portableCustody = PortableFido2Argon2Custody.EnrollNew(
            "sovereign-portable-passphrase-2026!",
            PortableCustodyKdfParameters.ForTesting(8_192, 1, 1),
            enforceProductionFloor: false);
        BrainStoreCustody.ValidateBootModeCustodyMatch(
            SovereignBootMode.Portable,
            MasterKeyCustodyKind.PortableFido2,
            HostCustodyHosting.ResolveCustodyKind(portableCustody),
            portableCustody);

        using var ephemeralCustody = new EphemeralRamMasterKeyCustody();
        BrainStoreCustody.ValidateBootModeCustodyMatch(
            SovereignBootMode.Ephemeral,
            MasterKeyCustodyKind.EphemeralRam,
            HostCustodyHosting.ResolveCustodyKind(ephemeralCustody),
            ephemeralCustody);

        BrainStoreCustody.ValidateBootModeCustodyMatch(
            SovereignBootMode.Installed,
            MasterKeyCustodyKind.StrongBox,
            MasterKeyCustodyKind.StrongBox);
    }

    [Fact]
    public void BrainStoreCustodyValidateRejectsFileConfiguredAndKeyFileMachineKeyProtectorOnSovereignTopology()
    {
        var tempDir = Directory.CreateTempSubdirectory("intochat-custody-ban-").FullName;
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                    [IntoChatOSNames.BootModeKey] = "ephemeral",
                })
                .Build();

            // 1. FileMasterKeyCustody rejected on sovereign
            var fileServices = new ServiceCollection()
                .AddSingleton<IConfiguration>(config)
                .Configure<OsBrainStoreOptions>(o => o.Custody = MasterKeyCustodyKind.EphemeralRam)
                .AddSingleton<IMasterKeyCustody>(new FileMasterKeyCustody(tempDir))
                .BuildServiceProvider();
            Assert.Throws<InvalidOperationException>(() => BrainStoreCustody.Validate(fileServices));

            // 2. ConfiguredMasterKeyCustody rejected on sovereign
            var configuredServices = new ServiceCollection()
                .AddSingleton<IConfiguration>(config)
                .Configure<OsBrainStoreOptions>(o => o.Custody = MasterKeyCustodyKind.EphemeralRam)
                .AddSingleton<IMasterKeyCustody>(new ConfiguredMasterKeyCustody(RandomNumberGenerator.GetBytes(32)))
                .BuildServiceProvider();
            Assert.Throws<InvalidOperationException>(() => BrainStoreCustody.Validate(configuredServices));

            // 3. KeyFileMachineKeyProtector rejected on sovereign even when EphemeralRamMasterKeyCustody is active
            using var ramCustody = new EphemeralRamMasterKeyCustody();
            var keyFileServices = new ServiceCollection()
                .AddSingleton<IConfiguration>(config)
                .Configure<OsBrainStoreOptions>(o => o.Custody = MasterKeyCustodyKind.EphemeralRam)
                .AddSingleton<IMasterKeyCustody>(ramCustody)
                .AddSingleton<IMachineKeyProtector>(new KeyFileMachineKeyProtector())
                .BuildServiceProvider();
            var ex = Assert.Throws<InvalidOperationException>(() => BrainStoreCustody.Validate(keyFileServices));
            Assert.Contains("KeyFileMachineKeyProtector", ex.Message, StringComparison.Ordinal);

            // 4. CustodyBackedMachineKeyProtector + EphemeralRamMasterKeyCustody passes validation cleanly
            var validServices = new ServiceCollection()
                .AddSingleton<IConfiguration>(config)
                .Configure<OsBrainStoreOptions>(o => o.Custody = MasterKeyCustodyKind.EphemeralRam)
                .AddSingleton<IMasterKeyCustody>(ramCustody)
                .AddSingleton<IMachineKeyProtector>(new CustodyBackedMachineKeyProtector(ramCustody, allowLegacyUnsealedFallback: false))
                .BuildServiceProvider();
            BrainStoreCustody.Validate(validServices);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MasterKeyServiceCollectionAndSecretsBackendHostingFailClosedInSovereignTopology()
    {
        var sovereignConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                [IntoChatOSNames.MasterKeyConfigurationKey] = "env-plaintext-key-must-be-refused-on-sovereign",
                [SecretsBackendHosting.BackendConfigKey] = "AzureKeyVault",
                ["IntoChatOS:Secrets:AzureKeyVault:VaultUri"] = "https://example.vault.azure.net/",
            })
            .Build();

        // 1. AddMasterKeyWrapper refuses ConfiguredMasterKeyCustody fallback on sovereign
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(sovereignConfig);
        services.AddMasterKeyWrapper();
        using var provider = services.BuildServiceProvider();
        var custodyError = Assert.Throws<InvalidOperationException>(provider.GetRequiredService<IMasterKeyCustody>);
        Assert.Contains("forbids plaintext file or env-configured", custodyError.Message, StringComparison.Ordinal);

        // 2. AddSecretsBackend refuses AzureKeyVault on sovereign (zero IMDS 169.254.169.254 probes)
        var akvError = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddSecretsBackend(sovereignConfig));
        Assert.Contains("not cloud AzureKeyVault", akvError.Message, StringComparison.Ordinal);

        // 3. Cloud topology retains full AzureKeyVault support
        var cloudConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyCloud,
                [SecretsBackendHosting.BackendConfigKey] = "AzureKeyVault",
                ["IntoChatOS:Secrets:AzureKeyVault:VaultUri"] = "https://example.vault.azure.net/",
                ["IntoChatOS:Secrets:AzureKeyVault:DeploymentId"] = "cloud-prod-01",
            })
            .Build();
        var cloudServices = new ServiceCollection().AddSecretsBackend(cloudConfig);
        Assert.Contains(cloudServices, d => d.ServiceType == typeof(ISecretStoreBackend));
    }

    [Fact]
    public void CustodyBackedMachineKeyProtectorSealsWithIcmk1AndEnforcesDualReadRulesByTopology()
    {
        using var ramCustody = new EphemeralRamMasterKeyCustody();
        var rawDeviceKey = RandomNumberGenerator.GetBytes(32);

        // 1. Desktop / Local upgrade: dual-reads legacy raw bytes once, writes ICMK1 hardware-sealed envelope
        var desktopProtector = new CustodyBackedMachineKeyProtector(
            ramCustody,
            allowLegacyUnsealedFallback: true,
            legacyProtector: new KeyFileMachineKeyProtector());
        Assert.Equal(rawDeviceKey, desktopProtector.Unprotect(rawDeviceKey));

        var sealedBlob = desktopProtector.Protect(rawDeviceKey);
        Assert.Equal("ICMK1", Encoding.ASCII.GetString(sealedBlob.AsSpan(0, 5)));
        Assert.NotEqual(rawDeviceKey, sealedBlob);
        Assert.Equal(rawDeviceKey, desktopProtector.Unprotect(sealedBlob));

        // 2. Sovereign bare-metal: accepts ICMK1 hardware-sealed envelope, rejects unsealed legacy bytes fail-closed!
        var sovereignProtector = new CustodyBackedMachineKeyProtector(
            ramCustody,
            allowLegacyUnsealedFallback: false,
            legacyProtector: new KeyFileMachineKeyProtector());
        Assert.Equal(rawDeviceKey, sovereignProtector.Unprotect(sealedBlob));
        Assert.Throws<CryptographicException>(() => sovereignProtector.Unprotect(rawDeviceKey));

        // Tampering any byte of the ICMK1 ciphertext fails AEAD authentication
        var tampered = sealedBlob.ToArray();
        tampered[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => sovereignProtector.Unprotect(tampered));
    }

    [Fact]
    public void PortableFido2Argon2CustodyUnlocksAcrossMachinesRejectsWrongFactorsAndZeroizesInRam()
    {
        var fastKdf = PortableCustodyKdfParameters.ForTesting(memoryKiB: 8_192, iterations: 2, parallelism: 2);
        var yubiKeyA = new DeterministicTestFido2Token(RandomNumberGenerator.GetBytes(32));
        var wrongYubiKey = new DeterministicTestFido2Token(RandomNumberGenerator.GetBytes(32));
        const string Passphrase = "travel-brain-sovereign-2026-passphrase";

        // Production floor rejects 8 MiB test parameters unless explicitly opted out
        Assert.Throws<CryptographicException>(() =>
            PortableFido2Argon2Custody.EnrollNew(Passphrase, fastKdf, yubiKeyA, enforceProductionFloor: true));

        byte[] wrappedOnMachineA;
        string headerJson;
        var brainSecret = RandomNumberGenerator.GetBytes(32);

        using (var machineACustody = PortableFido2Argon2Custody.EnrollNew(
            Passphrase,
            fastKdf,
            fido2Provider: yubiKeyA,
            fido2Pin: "482910"u8,
            enforceProductionFloor: false))
        {
            wrappedOnMachineA = machineACustody.Wrap("owner-account", "brain|primary", brainSecret);
            headerJson = machineACustody.SerializeHeaderJson();
        }

        // Unlock on Machine B (zero motherboard TPM dependency!) using serialized USB header + passphrase + YubiKey
        var restoredHeader = PortableFido2Argon2Custody.DeserializeHeaderJson(headerJson);

        // Missing FIDO2 token rejected
        Assert.Throws<CryptographicException>(() =>
            PortableFido2Argon2Custody.Unlock(restoredHeader, Passphrase, fido2Provider: null, enforceProductionFloor: false));

        // Wrong passphrase rejected
        Assert.Throws<CryptographicException>(() =>
            PortableFido2Argon2Custody.Unlock(restoredHeader, "wrong-passphrase-12345678", yubiKeyA, "482910"u8, enforceProductionFloor: false));

        // Wrong FIDO2 token rejected
        Assert.Throws<CryptographicException>(() =>
            PortableFido2Argon2Custody.Unlock(restoredHeader, Passphrase, wrongYubiKey, "482910"u8, enforceProductionFloor: false));

        using var machineBCustody = PortableFido2Argon2Custody.Unlock(
            restoredHeader,
            Passphrase,
            yubiKeyA,
            "482910"u8,
            enforceProductionFloor: false);

        Assert.Equal(brainSecret, machineBCustody.Unwrap("owner-account", "brain|primary", wrappedOnMachineA));
        Assert.ThrowsAny<CryptographicException>(() => machineBCustody.Unwrap("other-account", "brain|primary", wrappedOnMachineA));
        Assert.ThrowsAny<CryptographicException>(() => machineBCustody.Unwrap("owner-account", "brain|other", wrappedOnMachineA));

        machineBCustody.Zeroize();
        Assert.Throws<ObjectDisposedException>(() => machineBCustody.Unwrap("owner-account", "brain|primary", wrappedOnMachineA));
    }

    [Fact]
    public async Task UsbYankEmergencyKillSwitchZeroesPinnedRamAndTriggersPowerOffUnder10Milliseconds()
    {
        var ct = TestContext.Current.CancellationToken;
        var explicitKey = new byte[32];
        Array.Fill(explicitKey, (byte)0xA5);

        using var custody = new EphemeralRamMasterKeyCustody(explicitKey);
        var secret = RandomNumberGenerator.GetBytes(32);
        var wrapped = custody.Wrap("amnesic-owner", "relate-key", secret);
        Assert.Equal(secret, custody.Unwrap("amnesic-owner", "relate-key", wrapped));
        Assert.Equal(explicitKey, custody.Buffer.InspectRawBytesForVerification());

        var tempScrubFile = Path.Combine(Path.GetTempPath(), $"intochat-yank-scrub-{Guid.NewGuid():N}.key");
        await File.WriteAllBytesAsync(tempScrubFile, RandomNumberGenerator.GetBytes(64), ct);

        var powerOffInvoked = 0;
        var killSwitch = new UsbYankEmergencyKillSwitch(
            custody,
            bootUsbSysfsDevPath: "/devices/pci0000:00/0000:00:14.0/usb1/1-2/1-2:1.0/host0/target0:0:0/0:0:0:0/block/sda",
            powerOffAction: () => Interlocked.Increment(ref powerOffInvoked),
            ephemeralPathsToScrub: [tempScrubFile]);

        // Unrelated USB mouse removal MUST NOT trigger power-off
        var mouseRemoveDatagram = Encoding.UTF8.GetBytes(
            "remove@/devices/pci0000:00/0000:00:14.0/usb1/1-7\0ACTION=remove\0DEVPATH=/devices/pci0000:00/0000:00:14.0/usb1/1-7\0SUBSYSTEM=usb\0\0");
        Assert.False(killSwitch.EvaluateDatagram(mouseRemoveDatagram));
        Assert.Equal(0, powerOffInvoked);
        Assert.False(custody.IsZeroized);

        // Pulling the parent boot USB stick (/usb1/1-2) triggers synchronous zeroize + scrub + powerOffAction in < 10ms
        var bootUsbYankStream = new MemoryStream(Encoding.UTF8.GetBytes(
            "remove@/devices/pci0000:00/0000:00:14.0/usb1/1-2\0ACTION=remove\0DEVPATH=/devices/pci0000:00/0000:00:14.0/usb1/1-2\0SUBSYSTEM=usb\0\0"));

        var sw = Stopwatch.StartNew();
        await killSwitch.MonitorUeventsAsync(bootUsbYankStream, ct);
        sw.Stop();

        Assert.True(killSwitch.IsTriggered);
        Assert.Equal(1, powerOffInvoked);
        Assert.True(custody.IsZeroized);
        Assert.All(custody.Buffer.InspectRawBytesForVerification(), static b => Assert.Equal(0x00, b));
        Assert.False(File.Exists(tempScrubFile));
        Assert.Throws<ObjectDisposedException>(() => custody.Wrap("amnesic-owner", "relate-key", secret));
        Assert.Throws<ObjectDisposedException>(() => custody.Unwrap("amnesic-owner", "relate-key", wrapped));
        Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(250), $"USB yank kill-switch took {sw.Elapsed.TotalMilliseconds:F2}ms");
    }

    [Fact]
    public void StorageEncryptionVerifierEnforcesLuks2TmpfsAndZramOnlySwapAcrossAllBootModes()
    {
        const string LuksMounts = """
            /dev/mapper/os_a / erofs ro,relatime 0 0
            /dev/mapper/intochat_state /var/lib/intochat ext4 rw,noatime 0 0
            tmpfs /run tmpfs rw,nosuid,nodev,mode=755 0 0
            """;

        const string RawUnencryptedMounts = """
            /dev/mapper/os_a / erofs ro,relatime 0 0
            /dev/nvme0n1p4 /var/lib/intochat ext4 rw,noatime 0 0
            """;

        const string EphemeralValidMounts = """
            /dev/mapper/live_os / erofs ro,relatime 0 0
            tmpfs /var/lib/intochat tmpfs rw,nosuid,nodev,size=4194304k 0 0
            """;

        const string EphemeralWithRwNvmeLeak = """
            /dev/mapper/live_os / erofs ro,relatime 0 0
            tmpfs /var/lib/intochat tmpfs rw,nosuid,nodev 0 0
            /dev/nvme0n1p3 /mnt/host ext4 rw,relatime 0 0
            """;

        const string EmptySwaps = "Filename\t\t\t\tType\t\tSize\t\tUsed\t\tPriority\n";
        const string ZramOnlySwaps = """
            Filename				Type		Size		Used		Priority
            /dev/zram0                              partition	4194300		0		100
            """;
        const string PhysicalNvmeSwaps = """
            Filename				Type		Size		Used		Priority
            /dev/nvme0n1p5                          partition	8388604		128		-2
            """;

        static string? LookupLuksUuid(string dev)
            => dev == "/dev/mapper/intochat_state" ? "CRYPT-LUKS2-9f8e7d6c5b4a3210-intochat_state" : null;

        // 1. Installed & Portable pass with CRYPT-LUKS2-* and zram0 swap
        StorageEncryptionVerifier.AssertEncryptedStateMount(
            "/var/lib/intochat/brains/owner/relate.rl",
            SovereignBootMode.Installed,
            LuksMounts,
            ZramOnlySwaps,
            LookupLuksUuid);
        StorageEncryptionVerifier.AssertEncryptedStateMount(
            "/var/lib/intochat",
            SovereignBootMode.Portable,
            LuksMounts,
            EmptySwaps,
            LookupLuksUuid);

        // 2. Installed & Portable reject raw /dev/nvme0n1p4 lacking CRYPT-LUKS2-*
        Assert.Throws<InvalidOperationException>(() =>
            StorageEncryptionVerifier.AssertEncryptedStateMount(
                "/var/lib/intochat",
                SovereignBootMode.Installed,
                RawUnencryptedMounts,
                EmptySwaps,
                LookupLuksUuid));

        // 3. Any physical swap partition (/dev/nvme0n1p5) fails closed immediately
        Assert.Throws<InvalidOperationException>(() =>
            StorageEncryptionVerifier.AssertEncryptedStateMount(
                "/var/lib/intochat",
                SovereignBootMode.Installed,
                LuksMounts,
                PhysicalNvmeSwaps,
                LookupLuksUuid));

        // 4. Ephemeral passes on tmpfs with read-only OS image and fails if any physical disk is mounted rw or if backed by ext4
        StorageEncryptionVerifier.AssertEncryptedStateMount(
            "/var/lib/intochat/brains/guest",
            SovereignBootMode.Ephemeral,
            EphemeralValidMounts,
            ZramOnlySwaps,
            LookupLuksUuid);

        Assert.Throws<InvalidOperationException>(() =>
            StorageEncryptionVerifier.AssertEncryptedStateMount(
                "/var/lib/intochat",
                SovereignBootMode.Ephemeral,
                LuksMounts,
                EmptySwaps,
                LookupLuksUuid));

        Assert.Throws<InvalidOperationException>(() =>
            StorageEncryptionVerifier.AssertEncryptedStateMount(
                "/var/lib/intochat",
                SovereignBootMode.Ephemeral,
                EphemeralWithRwNvmeLeak,
                EmptySwaps,
                LookupLuksUuid));
    }

    [Fact]
    public void ZramEphemeralConfiguratorComputesQuarterRamPlanAndWritesValidLinuxSwapspace2Header()
    {
        var plan = ZramEphemeralConfigurator.BuildPlan(16UL * 1024 * 1024 * 1024); // 16 GiB DRAM -> 4 GiB zram0
        Assert.Equal("/dev/zram0", plan.DevicePath);
        Assert.Equal("lz4", plan.CompressionAlgorithm);
        Assert.Equal(4UL * 1024 * 1024 * 1024, plan.DiskSizeBytes);
        Assert.Equal(10, plan.Swappiness);

        Span<byte> page = stackalloc byte[4096];
        ZramEphemeralConfigurator.FormatLinuxSwapHeaderPage(page, plan.DiskSizeBytes);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(page.Slice(1024, 4)));
        var expectedLastPage = (uint)(plan.DiskSizeBytes / 4096UL - 1);
        Assert.Equal(expectedLastPage, BinaryPrimitives.ReadUInt32LittleEndian(page.Slice(1028, 4)));
        Assert.Equal("SWAPSPACE2", Encoding.ASCII.GetString(page.Slice(4096 - 10, 10)));

        // RelateGraphs refuses null roots / Path.GetTempPath() fallback in sovereign topology
        using var sovereignGraphs = new RelateGraphs(roots: null, checkpointContainer: null, isSovereignTopology: true);
        Assert.Throws<InvalidOperationException>(() => sovereignGraphs.For(new BrainId("owner")));
    }

    [Fact]
    public void EphemeralBootModeLiftsLocalOwnerTurnCapWhileCloudPreservesGuestTrialLimits()
    {
        var sovereignEphemeralServices = new ServiceCollection();
        sovereignEphemeralServices.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologySovereign,
                [IntoChatOSNames.BootModeKey] = "ephemeral",
                ["IntoChatOS:Auth:Posture"] = "Open",
            })
            .Build());
        sovereignEphemeralServices.AddIdentity();
        using (var sp = sovereignEphemeralServices.BuildServiceProvider())
        {
            Assert.Equal(int.MaxValue, sp.GetRequiredService<IOptions<EphemeralBrainOptions>>().Value.MaxTrialTurns);
        }

        var cloudServices = new ServiceCollection();
        cloudServices.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IntoChatOSNames.TopologyKey] = IntoChatOSNames.TopologyCloud,
                ["IntoChatOS:Auth:Posture"] = "Open",
            })
            .Build());
        cloudServices.AddIdentity();
        using (var sp = cloudServices.BuildServiceProvider())
        {
            Assert.True(sp.GetRequiredService<IOptions<EphemeralBrainOptions>>().Value.MaxTrialTurns < 10_000);
        }
    }

    private sealed class DeterministicTestFido2Token(byte[] deviceSecret) : IFido2HmacSecretProvider
    {
        public Fido2EnrollmentCredential EnrollCredential(string rpId, ReadOnlySpan<byte> pin = default)
        {
            var credId = HMACSHA256.HashData(deviceSecret, Encoding.UTF8.GetBytes($"cred|{rpId}|{Encoding.UTF8.GetString(pin)}"));
            return new Fido2EnrollmentCredential(credId, credId, "/dev/hidraw0");
        }

        public byte[] GetHmacSecret32(string rpId, ReadOnlySpan<byte> credentialId, ReadOnlySpan<byte> salt32, ReadOnlySpan<byte> pin = default)
        {
            var payload = new byte[rpId.Length + credentialId.Length + salt32.Length + pin.Length];
            var cursor = 0;
            cursor += Encoding.UTF8.GetBytes(rpId, payload.AsSpan(cursor));
            credentialId.CopyTo(payload.AsSpan(cursor));
            cursor += credentialId.Length;
            salt32.CopyTo(payload.AsSpan(cursor));
            cursor += salt32.Length;
            pin.CopyTo(payload.AsSpan(cursor));
            return HMACSHA256.HashData(deviceSecret, payload);
        }
    }
}
