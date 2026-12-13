using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Neurons;
using IntoChat.ComputeFabric;
using IntoChat.ComputeFabric.Domain;
using IntoChat.ComputeFabric.Domain.Attestation;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Aspire.Hosting.Distribution;
using IntoChat.OS.Aspire.Hosting.Virtualization;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Custody.StrongBox;
using IntoChat.OS.Host.Networking;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Modules.AI.Pricing;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Tests.Unit.Components.ComputeFabric;

/// <summary>
/// Exhaustive Milestone M6 cryptographic &amp; security verification covering:
/// <list type="bullet">
/// <item><see cref="DualSiliconAttestationVerifier"/> (<c>AMD SEV-SNP</c> + <c>Intel TDX</c> + <c>NVIDIA H200/B200 CC</c>) positive and all 9 negative attack vectors (#975, #976, #977, #978).</item>
/// <item><see cref="MeteredMeshShardStore"/> &amp; <see cref="ModelPriceList"/> zero-knowledge token/GiB pricing (#979).</item>
/// <item><see cref="StrongBoxMasterKeyCustody"/> &amp; <see cref="StrongBoxBiometricGate"/> (BFU PIN-only, AFU 48h/3-attempt/Lockdown auto-revocation) (#983, #991).</item>
/// <item><see cref="SovereignOsImagePackager"/> <c>confidential-enclave</c> headless UKI &amp; <c>linux-arm64</c> Re-Locked AVB <c>vbmeta.img</c>/<c>avb_pkmd.bin</c> + <c>adbd</c>/<c>zygote</c> scanner rejection (#980, #984).</item>
/// <item><see cref="MobileMemoryBudgetPolicy"/> + <see cref="FitRule"/> ARM64 3.0 GiB OOM guard &amp; <see cref="PushFreeMeshWakeup"/> Wi-Fi &lt;-&gt; 5G roaming (#988, #990).</item>
/// </list>
/// </summary>
public sealed class DualSiliconAttestationSecurityFacts
{
    private const string PinnedDmVerityRoot = "9a329610db17bc3eea3751d644362414689c3998bc5657288be38f7103b83358";

    [Fact]
    public async Task AcceptsValidAmdSevSnpGenoaPlusNvidiaH200CcAndIntelTdxPlusNvidiaB200CcQuotes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var harness = new SiliconPkiHarness();
        var nonce = RandomNumberGenerator.GetBytes(32);

        // 1. AMD SEV-SNP Genoa + NVIDIA H200 CC
        var snpCollector = harness.CreateSevSnpCollector();
        var snpBundle = await snpCollector.CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct);
        var snpResult = harness.Verifier.Verify(snpBundle, nonce, harness.EnclaveServerSpki, harness.TrustedMeasurements);
        Assert.True(snpResult.IsValid, snpResult.FailureReason);
        Assert.Equal(ConfidentialTeeKinds.AmdSevSnp, snpResult.CpuTeeKind);

        // 2. Intel TDX + NVIDIA Blackwell B200 CC
        var tdxCollector = harness.CreateIntelTdxCollector(ConfidentialTeeKinds.NvidiaCcB200);
        var tdxBundle = await tdxCollector.CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct);
        var tdxResult = harness.Verifier.Verify(tdxBundle, nonce, harness.EnclaveServerSpki, harness.TrustedMeasurements);
        Assert.True(tdxResult.IsValid, tdxResult.FailureReason);
        Assert.Equal(ConfidentialTeeKinds.IntelTdx, tdxResult.CpuTeeKind);
    }

    [Fact]
    public async Task RejectsSevSnpReportWhenDebugPolicyBit19OrMigrateMaBit18IsSet()
    {
        var ct = TestContext.Current.CancellationToken;
        using var harness = new SiliconPkiHarness();
        var nonce = RandomNumberGenerator.GetBytes(32);

        var debugCollector = harness.CreateSevSnpCollector(guestPolicy: DualSiliconAttestationVerifier.SevSnpPolicyDebugBit);
        var debugBundle = await debugCollector.CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct);
        var debugRes = harness.Verifier.Verify(debugBundle, nonce, harness.EnclaveServerSpki, harness.TrustedMeasurements);
        Assert.False(debugRes.IsValid);
        Assert.Contains("DEBUG", debugRes.FailureReason, StringComparison.OrdinalIgnoreCase);

        var migrateCollector = harness.CreateSevSnpCollector(guestPolicy: DualSiliconAttestationVerifier.SevSnpPolicyMigrateMaBit);
        var migrateBundle = await migrateCollector.CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct);
        var migrateRes = harness.Verifier.Verify(migrateBundle, nonce, harness.EnclaveServerSpki, harness.TrustedMeasurements);
        Assert.False(migrateRes.IsValid);
        Assert.Contains("MIGRATE_MA", migrateRes.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectsQuoteWhenObservedTlsPeerSpkiDiffersFromReportDataBindingOrNonceIsStale()
    {
        var ct = TestContext.Current.CancellationToken;
        using var harness = new SiliconPkiHarness();
        var nonce = RandomNumberGenerator.GetBytes(32);
        var bundle = await harness.CreateSevSnpCollector().CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct);

        // Hypervisor MITM relays quote over an attacker-controlled TLS certificate!
        using var attackerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var attackerSpki = attackerKey.ExportSubjectPublicKeyInfo();
        var mitmRes = harness.Verifier.Verify(bundle, nonce, attackerSpki, harness.TrustedMeasurements);
        Assert.False(mitmRes.IsValid);
        Assert.Contains("MITM", mitmRes.FailureReason, StringComparison.OrdinalIgnoreCase);

        // Stale / replayed 32-byte challenge nonce
        var staleNonce = RandomNumberGenerator.GetBytes(32);
        var replayRes = harness.Verifier.Verify(bundle, staleNonce, harness.EnclaveServerSpki, harness.TrustedMeasurements);
        Assert.False(replayRes.IsValid);
        Assert.Contains("nonce", replayRes.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectsIntelTdxQuoteWhenDebugBitSetOrMrtdDoesNotMatchPinnedSovereignUkiDigest()
    {
        var ct = TestContext.Current.CancellationToken;
        using var harness = new SiliconPkiHarness();
        var nonce = RandomNumberGenerator.GetBytes(32);

        // 1. TDATTRIBUTES.DEBUG == 1
        var debugTdx = await harness.CreateIntelTdxCollector(
            tdAttributes: IntelTdxQuoteVerifier.TdAttrSeptVeDisableBit | IntelTdxQuoteVerifier.TdAttrDebugBit)
            .CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct);
        var debugRes = harness.Verifier.Verify(debugTdx, nonce, harness.EnclaveServerSpki, harness.TrustedMeasurements);
        Assert.False(debugRes.IsValid);
        Assert.Contains("DEBUG", debugRes.FailureReason, StringComparison.OrdinalIgnoreCase);

        // 2. Unpinned MRTD
        var unpinnedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { new('f', 96) };
        var validTdx = await harness.CreateIntelTdxCollector().CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct);
        var unpinnedRes = harness.Verifier.Verify(validTdx, nonce, harness.EnclaveServerSpki, unpinnedSet);
        Assert.False(unpinnedRes.IsValid);
        Assert.Contains("MRTD", unpinnedRes.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectsBundleWhenForgedArkRootExpiredVcekSnpTcbDowngradeOrNvidiaGpuDevToolsOn()
    {
        var ct = TestContext.Current.CancellationToken;
        using var harness = new SiliconPkiHarness();
        var nonce = RandomNumberGenerator.GetBytes(32);

        // 1. TCB SPL downgrade (< minimum 3)
        var downgraded = await harness.CreateSevSnpCollector(snpTcbSpl: 1)
            .CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct);
        var tcbRes = harness.Verifier.Verify(downgraded, nonce, harness.EnclaveServerSpki, harness.TrustedMeasurements);
        Assert.False(tcbRes.IsValid);
        Assert.Contains("TCB downgrade", tcbRes.FailureReason, StringComparison.OrdinalIgnoreCase);

        // 2. Forged untrusted ARK root CA
        using var rogueCaKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var rogueReq = new CertificateRequest("CN=Rogue Untrusted ARK", rogueCaKey, HashAlgorithmName.SHA384);
        rogueReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var rogueCert = rogueReq.CreateSelfSigned(harness.Now.AddDays(-1), harness.Now.AddDays(30));
        var forgedChainBundle = (await harness.CreateSevSnpCollector().CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct))
            with
        { CpuCertChainDer = [rogueCert.RawData] };
        var forgedRes = harness.Verifier.Verify(forgedChainBundle, nonce, harness.EnclaveServerSpki, harness.TrustedMeasurements);
        Assert.False(forgedRes.IsValid);

        // 3. Expired VCEK certificate (clock advanced 10 years past validity)
        var futureClock = new FakeTimeProvider(harness.Now.AddYears(10));
        var futureVerifier = new DualSiliconAttestationVerifier(harness.Policy, futureClock);
        var validBundle = await harness.CreateSevSnpCollector().CollectQuoteAsync(new ConfidentialAttestationChallenge(nonce), ct);
        var expiredRes = futureVerifier.Verify(validBundle, nonce, harness.EnclaveServerSpki, harness.TrustedMeasurements);
        Assert.False(expiredRes.IsValid);

        // 4. Enclave startup refuses NVML DevToolsMode == ON, and client rejects tampered GPU SPDM quote
        Assert.Throws<InvalidOperationException>(() => harness.CreateSevSnpCollector(gpuDevToolsOff: false));
        var tamperedGpuQuote = (byte[])validBundle.GpuSpdmMeasurementQuote.Clone();
        tamperedGpuQuote[5] = 0x01; // Clear DEVTOOLS_OFF bit
        var gpuRes = harness.Verifier.Verify(
            validBundle with { GpuSpdmMeasurementQuote = tamperedGpuQuote },
            nonce,
            harness.EnclaveServerSpki,
            harness.TrustedMeasurements);
        Assert.False(gpuRes.IsValid);
        Assert.Contains("DevTools", gpuRes.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MeteredMeshShardStoreAndConfidentialModelPriceListRecordCiphertextGibAndTokenMicrosWithZeroPlaintext()
    {
        var ct = TestContext.Current.CancellationToken;
        var prices = new ModelPriceList();
        Assert.Equal(400_000L, prices.MicrosPerUnit(CostKind.Model, "confidential-llama-3.3-70b-h200:input"));
        Assert.Equal(1_200_000L, prices.MicrosPerUnit(CostKind.Model, "confidential-llama-3.3-70b-h200:output"));
        Assert.Equal(80_000L, prices.MicrosPerUnit(CostKind.Storage, ModelPriceList.ConfidentialCiphertextStorageItem));

        var tempStoreDir = Path.Combine(Path.GetTempPath(), $"intochat-metered-shard-{Guid.NewGuid():N}");
        try
        {
            using var fsStore = new FileSystemMeshShardStore(tempStoreDir);
            var meter = new RecordingCostMeter();
            var metered = new MeteredMeshShardStore(fsStore, meter, Funding.Integration);

            var ciphertext = RandomNumberGenerator.GetBytes(4096);
            var cid = ShardCid.Compute(ciphertext);
            await metered.PutShardAsync("owner-secret-brain-id", cid, ciphertext, quotaBytes: 10 * 1024 * 1024, ct);
            // Idempotent re-put of identical ShardCid MUST NOT double-charge!
            await metered.PutShardAsync("owner-secret-brain-id", cid, ciphertext, quotaBytes: 10 * 1024 * 1024, ct);

            var single = Assert.Single(meter.Recorded);
            Assert.Equal(CostKind.Storage, single.Kind);
            Assert.Equal("gib", single.Unit);
            // Raw brain ID never appears in costId (SHA-256 prefix hashed)
            Assert.DoesNotContain("owner-secret-brain-id", single.CostId, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempStoreDir)) { Directory.Delete(tempStoreDir, recursive: true); }
        }
    }

    [Fact]
    public void StrongBoxMasterKeyCustodyAndBiometricGateEnforceRelockedAvbWeaverPinBfu48hAndLockdown()
    {
        var fakeClock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));
        // Software Keymint or Unlocked Bootloader MUST fail closed!
        var softwareTransport = new SimulatedTitanM2StrongBox { SecurityLevel = KeymintSecurityLevel.Software };
        Assert.Throws<CryptographicException>(() => new StrongBoxMasterKeyCustody(softwareTransport));
        var unlockedTransport = new SimulatedTitanM2StrongBox { BootloaderLocked = false };
        Assert.Throws<CryptographicException>(() => new StrongBoxMasterKeyCustody(unlockedTransport));

        // Re-locked Yellow AVB Verified Boot succeeds and wraps/unwraps inside hardware SE
        var transport = new SimulatedTitanM2StrongBox();
        var custody = new StrongBoxMasterKeyCustody(transport);
        Assert.Equal(DigitalBrain.Identity.Local.Custody.MasterKeyCustodyKind.StrongBox, HostCustodyHosting.ResolveCustodyKind(custody));
        BrainStoreCustody.ValidateBootModeCustodyMatch(
            SovereignBootMode.Installed,
            DigitalBrain.Identity.Local.Custody.MasterKeyCustodyKind.StrongBox,
            HostCustodyHosting.ResolveCustodyKind(custody),
            custody);

        var wrapped = custody.Wrap("phone-owner", "relate-root", "arm64-brain-secret"u8.ToArray());
        var unwrapped = custody.Unwrap("phone-owner", "relate-root", wrapped);
        Assert.Equal("arm64-brain-secret"u8.ToArray(), unwrapped);

        // BFU / AFU Biometric Gate (#991)
        var hmacKey = RandomNumberGenerator.GetBytes(32);
        var gate = new StrongBoxBiometricGate(custody, hmacKey, expectedUserId: 1, clock: fakeClock);
        var validBioToken = StrongBoxBiometricGate.MintSignedToken(hmacKey, challenge: 777UL, userId: 1, authenticatorId: 99, timestampMillis: 1000);

        // 1. Cold boot BFU: fingerprint MUST be refused before Weaver PIN!
        Assert.Equal(BiometricGateDecision.RefusedBeforeFirstPinUnlockBfu, gate.TryUnlockWithBiometricToken(777UL, validBioToken));

        // 2. Owner enters Weaver PIN -> enters AFU -> valid fingerprint token unlocks!
        _ = gate.UnlockWithWeaverPin(0, "839201");
        Assert.True(gate.CanAttemptBiometricUnlock);
        Assert.Equal(BiometricGateDecision.Unlocked, gate.TryUnlockWithBiometricToken(777UL, validBioToken));

        // 3. 1-tap Lockdown revokes biometric immediately until next Weaver PIN
        gate.EngageLockdown();
        Assert.Equal(BiometricGateDecision.RefusedLockdownActive, gate.TryUnlockWithBiometricToken(777UL, validBioToken));
        _ = gate.UnlockWithWeaverPin(0, "839201");

        // 4. >= 48 hours elapsed without PIN -> biometric auto-expires!
        fakeClock.Advance(TimeSpan.FromHours(48));
        Assert.Equal(BiometricGateDecision.RefusedPinReauthIntervalExpired48Hours, gate.TryUnlockWithBiometricToken(777UL, validBioToken));
        _ = gate.UnlockWithWeaverPin(0, "839201");

        // 5. 3 failed biometric touches -> locks out biometric until Weaver PIN
        for (var i = 0; i < 3; i++)
        {
            _ = gate.TryUnlockWithBiometricToken(777UL, validBioToken with { Challenge = 123UL });
        }

        Assert.Equal(BiometricGateDecision.RefusedTooManyFailedBiometricAttempts, gate.TryUnlockWithBiometricToken(777UL, validBioToken));
    }

    [Fact]
    public async Task Arm64AvbPackagingConfidentialUkiMobileOomBudgetAndPushFree5GRoamingHoldInvariants()
    {
        var ct = TestContext.Current.CancellationToken;
        var repoRoot = DistributionOptions.FindRepoRoot();
        var tempOut = Path.Combine(Path.GetTempPath(), $"intochat-m6-pkg-{Guid.NewGuid():N}");
        try
        {
            // 1. Confidential Enclave headless UKI profile (#980)
            var enclaveOut = SovereignOsImagePackager.PackageDeterministicOsRelease(
                repoRoot, tempOut, "x86_64", "1.0.0", securityEpoch: 7,
                profile: SovereignOsImagePackager.ConfidentialEnclaveProfile);
            Assert.NotNull(enclaveOut.ConfidentialLaunchDigestHex);
            Assert.Equal(96, enclaveOut.ConfidentialLaunchDigestHex!.Length);
            var ukiAscii = System.Text.Encoding.UTF8.GetString(await File.ReadAllBytesAsync(enclaveOut.SignedUkiPath, ct));
            Assert.Contains("intochat.ssh=off intochat.debug=off", ukiAscii, StringComparison.Ordinal);

            // 2. linux-arm64 Mainline UKI + Pixel Re-Locked AVB bundle (#984) + adbd/zygote ban
            var arm64Out = SovereignOsImagePackager.PackageDeterministicOsRelease(
                repoRoot, tempOut, "linux-arm64", "1.0.0", securityEpoch: 7);
            Assert.True(File.Exists(arm64Out.PhoneAvbBundleZipPath));
            Assert.True(File.Exists(arm64Out.AvbCustomPublicKeyMetadataPath));
            Assert.Contains("adbd", RootfsForbiddenBinaryScanner.ForbiddenExecutables);
            Assert.Contains("zygote", RootfsForbiddenBinaryScanner.ForbiddenExecutables);

            // 3. ARM64 QEMU AAVMF 390x844 mobile portrait motherboard args (#987)
            var armSpec = new QemuVmSpec(
                arm64Out.HybridIsoPath, null, "/usr/share/AAVMF/AAVMF_CODE.secboot.fd",
                "/tmp/AAVMF_VARS.fd", "/tmp/swtpm", Headless: true, Architecture: "arm64");
            var qemuArgs = QemuMotherboardRunner.BuildQemuArguments(armSpec, "/tmp/swtpm.sock");
            Assert.Equal("qemu-system-aarch64", QemuMotherboardRunner.ResolveQemuBinary("arm64"));
            Assert.Contains("virt,gic-version=3,accel=tcg", qemuArgs);
            Assert.Contains("virtio-gpu-pci,xres=390,yres=844", qemuArgs);

            // 4. Mobile 8 GiB LPDDR5X OOM guard (#988): admits 2B Q4 (~1.5 GiB), rejects 14B (~9 GiB)
            var phone8Gb = new Hardware(8L * 1024 * 1024 * 1024, 6L * 1024 * 1024 * 1024, [Accelerator.Cpu, Accelerator.Vulkan, Accelerator.Npu]);
            Assert.Equal(Fit.Good, FitRule.Of(1_500_000_000L, phone8Gb));
            Assert.Equal(Fit.WontFit, FitRule.Of(8_500_000_000L, phone8Gb));
            var budgetOk = MobileMemoryBudgetPolicy.EvaluateTier0ModelLoad(
                8L * MobileMemoryBudgetPolicy.GiB, 1_500_000_000L, onAcPower: false, System.Runtime.InteropServices.Architecture.Arm64);
            Assert.True(budgetOk.Admitted);
            Assert.False(budgetOk.AllowWeightMlock);
            Assert.Equal(TimeSpan.FromSeconds(90), budgetOk.IdleUnloadTimeout);

            // 5. PushFreeMeshWakeup Wi-Fi -> 5G wwan0 roaming handoff (< 80ms, zero FCM) (#990)
            var wgSpy = new SpyWireGuardBackend();
            var wg = new WireGuardPeerManager(wgSpy);
            using var wakeup = new PushFreeMeshWakeup(wg, verifyMtls7443Ping: static _ => Task.FromResult(true));
            var homeKey = WireGuardKeypair.Generate().PublicKey32;
            var receipt = await wakeup.HandleLinkTransitionAsync(
                new NetworkLinkTransition(MobileRadioLinkKind.WifiWlan0, MobileRadioLinkKind.Cellular5GWwan0, System.Net.IPAddress.Parse("100.64.12.9")),
                WireGuardPeerManager.PersonalClusterInterface,
                homeKey,
                new System.Net.IPEndPoint(System.Net.IPAddress.Parse("203.0.113.10"), 51820),
                onAcPower: false,
                screenInteractive: false,
                ct);
            Assert.True(receipt.MtlsChannelVerifiedWithoutDrop);
            Assert.Equal(PushFreeMeshWakeup.CellularBatteryStandbyKeepaliveSeconds, receipt.AppliedKeepaliveSeconds);
            Assert.Equal(1, wgSpy.RoamCalls);
        }
        finally
        {
            if (Directory.Exists(tempOut)) { Directory.Delete(tempOut, recursive: true); }
        }
    }

    internal sealed class SiliconPkiHarness : IDisposable
    {
        public DateTimeOffset Now { get; } = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
        public ECDsa AmdArkRootKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        public ECDsa AmdVcekLeafKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        public ECDsa IntelRootKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public ECDsa IntelPckLeafKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public ECDsa NvidiaRootKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        public ECDsa NvidiaGpuLeafKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        public ECDsa EnclaveTlsKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public byte[] EnclaveServerSpki { get; }
        public byte[] LaunchMeasurement48 { get; } = SHA384.HashData("intochat-confidential-enclave-uki-v1"u8);
        public byte[] NvidiaRim32 { get; } = SHA256.HashData("nvidia-h200-b200-cc-rim-v1"u8);
        public HashSet<string> TrustedMeasurements { get; }
        public SiliconAttestationPolicy Policy { get; }
        public DualSiliconAttestationVerifier Verifier { get; }

        private readonly byte[][] _amdChainDer;
        private readonly byte[][] _intelChainDer;
        private readonly byte[][] _nvidiaChainDer;

        public SiliconPkiHarness()
        {
            EnclaveServerSpki = EnclaveTlsKey.ExportSubjectPublicKeyInfo();
            var (amdRoot, amdLeaf) = BuildCaAndLeaf("CN=AMD SEV-SNP Genoa ARK Root", AmdArkRootKey, "CN=AMD SEV-SNP VCEK", AmdVcekLeafKey, HashAlgorithmName.SHA384, Now);
            var (intelRoot, intelLeaf) = BuildCaAndLeaf("CN=Intel SGX/TDX Root CA", IntelRootKey, "CN=Intel TDX PCK Leaf", IntelPckLeafKey, HashAlgorithmName.SHA256, Now);
            var (nvRoot, nvLeaf) = BuildCaAndLeaf("CN=NVIDIA Silicon Device Identity Root", NvidiaRootKey, "CN=NVIDIA H200/B200 SPDM Leaf", NvidiaGpuLeafKey, HashAlgorithmName.SHA384, Now);

            _amdChainDer = [amdLeaf, amdRoot];
            _intelChainDer = [intelLeaf, intelRoot];
            _nvidiaChainDer = [nvLeaf, nvRoot];

            TrustedMeasurements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                Convert.ToHexStringLower(LaunchMeasurement48),
            };

            Policy = new SiliconAttestationPolicy(
                TrustedAmdArkRootsDer: [amdRoot],
                TrustedIntelTdxRootsDer: [intelRoot],
                TrustedNvidiaGpuRootsDer: [nvRoot],
                TrustedNvidiaRimMeasurementsHex: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Convert.ToHexStringLower(NvidiaRim32) },
                TrustedDmVerityRootHashesHex: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { PinnedDmVerityRoot },
                MinimumSnpTcbVersion: 3);

            Verifier = new DualSiliconAttestationVerifier(Policy, new FakeTimeProvider(Now));
        }

        public LinuxTeeQuoteCollector CreateSevSnpCollector(
            ulong guestPolicy = 0x30000UL,
            byte snpTcbSpl = 5,
            bool gpuDevToolsOff = true)
        {
            var cpu = new SimSevSnpCpu(AmdVcekLeafKey, _amdChainDer, guestPolicy, snpTcbSpl, LaunchMeasurement48);
            var gpu = new SimNvidiaCcGpu(NvidiaGpuLeafKey, _nvidiaChainDer, NvidiaRim32, ConfidentialTeeKinds.NvidiaCcH200, gpuDevToolsOff);
            return new LinuxTeeQuoteCollector(cpu, gpu, EnclaveServerSpki, PinnedDmVerityRoot);
        }

        public LinuxTeeQuoteCollector CreateIntelTdxCollector(
            string gpuKind = ConfidentialTeeKinds.NvidiaCcB200,
            ulong tdAttributes = IntelTdxQuoteVerifier.TdAttrSeptVeDisableBit)
        {
            var cpu = new SimIntelTdxCpu(IntelPckLeafKey, _intelChainDer, tdAttributes, LaunchMeasurement48);
            var gpu = new SimNvidiaCcGpu(NvidiaGpuLeafKey, _nvidiaChainDer, NvidiaRim32, gpuKind, devToolsOff: true);
            return new LinuxTeeQuoteCollector(cpu, gpu, EnclaveServerSpki, PinnedDmVerityRoot);
        }

        public void Dispose()
        {
            AmdArkRootKey.Dispose();
            AmdVcekLeafKey.Dispose();
            IntelRootKey.Dispose();
            IntelPckLeafKey.Dispose();
            NvidiaRootKey.Dispose();
            NvidiaGpuLeafKey.Dispose();
            EnclaveTlsKey.Dispose();
        }

        private static (byte[] RootDer, byte[] LeafDer) BuildCaAndLeaf(
            string caSubject, ECDsa caKey, string leafSubject, ECDsa leafKey, HashAlgorithmName hashAlg, DateTimeOffset now)
        {
            var caReq = new CertificateRequest(caSubject, caKey, hashAlg);
            caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            caReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.DigitalSignature, true));
            using var caCert = caReq.CreateSelfSigned(now.AddYears(-1), now.AddYears(5));

            var leafReq = new CertificateRequest(leafSubject, leafKey, hashAlg);
            leafReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            leafReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            using var leafCert = leafReq.Create(caCert, now.AddMinutes(-5), now.AddYears(2), RandomNumberGenerator.GetBytes(16));
            return (caCert.RawData, leafCert.RawData);
        }

        private sealed class SimSevSnpCpu(ECDsa key, byte[][] chain, ulong policy, byte spl, byte[] meas48) : ICpuTeeHardwareDevice
        {
            public string CpuTeeKind => ConfidentialTeeKinds.AmdSevSnp;
            public bool IsAvailable => true;
            public (byte[] AttestationReport, byte[][] CertChainDer) GetExtendedReport(ReadOnlySpan<byte> reportData64)
                => (DualSiliconAttestationVerifier.BuildSignedSevSnpReport(key, policy, vmpl: 0, spl, meas48, reportData64), chain);
        }

        private sealed class SimIntelTdxCpu(ECDsa key, byte[][] chain, ulong tdAttrs, byte[] mrtd48) : ICpuTeeHardwareDevice
        {
            public string CpuTeeKind => ConfidentialTeeKinds.IntelTdx;
            public bool IsAvailable => true;
            public (byte[] AttestationReport, byte[][] CertChainDer) GetExtendedReport(ReadOnlySpan<byte> reportData64)
                => (IntelTdxQuoteVerifier.BuildSignedTdxQuoteV4(key, tdAttrs, mrtd48, reportData64), chain);
        }

        private sealed class SimNvidiaCcGpu(ECDsa key, byte[][] chain, byte[] rim32, string kind, bool devToolsOff) : INvidiaConfComputeProbe
        {
            public NvidiaConfComputeStatus QueryConfComputeAndSpdmQuote(ReadOnlySpan<byte> challengeNonce32)
            {
                var quote = LinuxTeeQuoteCollector.BuildSignedNvidiaSpdmQuote(key, ccEnabled: true, devToolsOff, pcieIdeActive: true, challengeNonce32, rim32);
                return new NvidiaConfComputeStatus(true, devToolsOff, true, kind, quote, chain);
            }
        }
    }

    private sealed class RecordingCostMeter : ICostMeter
    {
        public List<Cost> Recorded { get; } = [];

        public ValueTask<Cost> RecordAsync(CostKind kind, string item, decimal quantity, string unit, Funding funding, string costId, CancellationToken cancellationToken, CostSubject? subject = null)
        {
            var c = new Cost { TraceId = "t1", CostId = costId, Kind = kind, Item = item, Quantity = quantity, Unit = unit, Micros = 100 };
            Recorded.Add(c);
            return ValueTask.FromResult(c);
        }

        public ValueTask<ExternalCallHandle> BeginExternalCallAsync(ExternalCallRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask MarkExternalCallDispatchStartedAsync(ExternalCallHandle handle, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<ExternalCallCompletion> CompleteExternalCallAsync(ExternalCallHandle handle, ExternalCallOutcome outcome, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class SimulatedTitanM2StrongBox : IStrongBoxKeymintTransport
    {
        private readonly byte[] _siliconMaster = RandomNumberGenerator.GetBytes(32);
        public KeymintSecurityLevel SecurityLevel { get; set; } = KeymintSecurityLevel.StrongBox;
        public bool BootloaderLocked { get; set; } = true;
        public byte[] AvbHash32 { get; } = SHA256.HashData("avb-yellow-verified-intochat-phone"u8);

        public StrongBoxHardwareAttestationState QueryHardwareState()
            => new(SecurityLevel, BootloaderLocked ? AvbVerifiedBootState.SelfSignedYellowVerified : AvbVerifiedBootState.UnlockedOrange, BootloaderLocked, AvbHash32, 7);

        public WeaverThrottleReply VerifyWeaverPin(uint slotId, ReadOnlySpan<byte> ownerPinUtf8)
            => ownerPinUtf8.SequenceEqual("839201"u8)
                ? new WeaverThrottleReply(true, SHA256.HashData(ownerPinUtf8), TimeSpan.Zero, 10)
                : new WeaverThrottleReply(false, null, TimeSpan.FromSeconds(30), 9);

        public byte[] GenerateHardwareBoundKeyBlob(bool requireRollbackResistance, ReadOnlySpan<byte> verifiedBootHash32)
            => HMACSHA256.HashData(_siliconMaster, verifiedBootHash32);

        public byte[] HardwareAesGcmEncrypt(ReadOnlySpan<byte> keyBlob, ReadOnlySpan<byte> nonce12, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad)
        {
            var key = HMACSHA256.HashData(_siliconMaster, keyBlob);
            var cipher = new byte[plaintext.Length];
            var tag = new byte[16];
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce12, plaintext, cipher, tag, aad);
            return [.. cipher, .. tag];
        }

        public byte[] HardwareAesGcmDecrypt(ReadOnlySpan<byte> keyBlob, ReadOnlySpan<byte> nonce12, ReadOnlySpan<byte> ciphertextWithTag, ReadOnlySpan<byte> aad)
        {
            var key = HMACSHA256.HashData(_siliconMaster, keyBlob);
            var cipher = ciphertextWithTag[..^16];
            var tag = ciphertextWithTag[^16..];
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce12, cipher, tag, plain, aad);
            return plain;
        }
    }

    private sealed class SpyWireGuardBackend : IWireGuardBackend
    {
        public int RoamCalls { get; private set; }
        public Task ConfigureInterfaceAsync(string interfaceName, byte[] privateKey32, int listenUdpPort, IReadOnlyList<WireGuardPeerConfig> peers, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdatePeerPresharedKeyAsync(string interfaceName, byte[] peerPublicKey32, byte[] presharedKey32, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdatePeerRoamingAndKeepaliveAsync(string interfaceName, byte[] peerPublicKey32, System.Net.IPEndPoint? newEndpoint, int persistentKeepaliveSeconds, CancellationToken ct = default)
        {
            RoamCalls++;
            return Task.CompletedTask;
        }
    }
}
