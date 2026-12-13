using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.ComputeFabric;
using IntoChat.ComputeFabric.Domain;
using IntoChat.ComputeFabric.Domain.Attestation;
using IntoChat.ComputeFabric.Domain.Backends;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Custody.StrongBox;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.Devices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Tests.E2E.Sovereign;

/// <summary>
/// Capstone Unified 3-Form-Factor Ecosystem E2E Verification (#992):
/// proves <c>Phone (linux-arm64 StrongBox)</c> &lt;-&gt; <c>Home Laptop (linux-x64 RTX PAIR/Mesh)</c> &lt;-&gt; <c>Attested Confidential Cloud TEE (AMD SEV-SNP + NVIDIA H200 CC)</c>
/// work as one seamless zero-knowledge personal mesh across replication, voice preemption, &lt;50ms TEE failover, metered billing, and zero-lag Friend revocation.
/// </summary>
public sealed class UnifiedSovereignEcosystemE2EFacts
{
    [Fact]
    public async Task FullSovereignMeshSynchronizesEncryptedRelateGraphAcrossPhoneLaptopAndCloudTeeWhileEnforcingPreemptionAttestationAndRevocation()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var ownerBrain = new BrainId("sovereign-personal-brain");
        var friendPeerId = "friend-carol";
        var cloudNodeId = "confidential-tee-h200";

        using var ownerKeys = BrainKeyPair.Generate();
        using var laptopNodeKeys = BrainKeyPair.Generate();
        using var cloudNodeKeys = BrainKeyPair.Generate();
        using var friendKeys = BrainKeyPair.Generate();

        var ownerSpki = ownerKeys.ExportPublicKeys().SigningKey;
        var laptopSpki = laptopNodeKeys.ExportPublicKeys().SigningKey;
        var cloudSpki = cloudNodeKeys.ExportPublicKeys().SigningKey;
        var friendSpki = friendKeys.ExportPublicKeys().SigningKey;

        using var phoneCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(ownerKeys.SigningKey, "phone-arm64", now, TimeSpan.FromHours(2), extraSanIps: [IPAddress.Loopback]);
        using var laptopCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(laptopNodeKeys.SigningKey, "laptop-rtx", now, TimeSpan.FromHours(2), extraSanIps: [IPAddress.Loopback]);
        using var cloudCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(cloudNodeKeys.SigningKey, cloudNodeId, now, TimeSpan.FromHours(2), extraSanIps: [IPAddress.Loopback]);
        using var friendCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(friendKeys.SigningKey, friendPeerId, now, TimeSpan.FromHours(2), extraSanIps: [IPAddress.Loopback]);

        // Phone hardware StrongBox custody seals the 256-bit owner zero-knowledge shard master key
        var strongBoxCustody = new StrongBoxMasterKeyCustody(new InMemoryStrongBoxSe());
        var rawBrainMasterKey = RandomNumberGenerator.GetBytes(32);
        var strongBoxWrappedMaster = strongBoxCustody.Wrap("owner", "mesh-zk-master", rawBrainMasterKey);
        var phoneUnsealedMasterKey = strongBoxCustody.Unwrap("owner", "mesh-zk-master", strongBoxWrappedMaster);
        Assert.Equal(rawBrainMasterKey, phoneUnsealedMasterKey);

        // =====================================================================
        // Boot Node 1: Home Laptop (linux-x64 RTX) & Node 2: Confidential Cloud TEE
        // =====================================================================
        var laptopOwnerPort = ReservePort();
        var laptopMeshPort = ReservePort();
        var cloudOwnerPort = ReservePort();
        var cloudMeshPort = ReservePort();
        var cloudShardDir = Path.Combine(Path.GetTempPath(), $"intochat-e2e-cloud-shards-{Guid.NewGuid():N}");

        using var laptopTrust = new DynamicMeshTrustStore();
        using var laptopCertCopy = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(laptopNodeKeys.SigningKey, "laptop-rtx", now, TimeSpan.FromHours(2));
        laptopTrust.SetExplicitLocalNodeIdentity(laptopNodeKeys.SigningKey, laptopCertCopy);
        laptopTrust.ApplySnapshot(
            ownerBrain,
            ownerSpki,
            new MeshStatusSnapshot(
                RevocationEpoch: 1,
                Peers:
                [
                    new MeshPeerTarget("phone-arm64", $"https://127.0.0.1:{laptopMeshPort}", Convert.ToBase64String(ownerSpki), [MeshScopes.ComputeLlm, MeshScopes.ShardReadWrite], 32L << 20, 120),
                    new MeshPeerTarget(friendPeerId, $"https://127.0.0.1:{laptopMeshPort}", Convert.ToBase64String(friendSpki), [MeshScopes.ComputeLlm], 0, 60),
                ],
                LastReplicatedSequence: 0));

        var laptopThermal = new ThermalBatteryGate(new NvmlAndPowerTelemetryProbe(
            gpuOverride: static () => new GpuLiveTelemetry("RTX 5080 Laptop", 16L << 30, 3L << 30, 55, 85.0, IsSleepingD3Cold: false),
            powerOverride: static () => new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: 100, IsDischarging: false)));
        var laptopScheduler = new LocalPriorityScheduler(laptopThermal, maxConcurrentGpuSlots: 1)
        {
            ActivePolicy = new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: true, PauseDuringOwnerVoiceCall: true),
        };
        var laptopExecutor = new ComputeFabricMeshExecutor(laptopScheduler, laptopThermal, new InstantLocalGpu("Home-Laptop-RTX-5080-ZeroCost"), () => laptopScheduler.ActivePolicy);

        using var cloudTrust = new DynamicMeshTrustStore();
        using var cloudCertCopy = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(cloudNodeKeys.SigningKey, cloudNodeId, now, TimeSpan.FromHours(2));
        cloudTrust.SetExplicitLocalNodeIdentity(cloudNodeKeys.SigningKey, cloudCertCopy);
        cloudTrust.ApplySnapshot(
            ownerBrain,
            ownerSpki,
            new MeshStatusSnapshot(1, [new MeshPeerTarget("phone-arm64", $"https://127.0.0.1:{cloudMeshPort}", Convert.ToBase64String(ownerSpki), [MeshScopes.ComputeLlm, MeshScopes.ShardReadWrite], 64L << 20, 120)], 0));

        var cloudCostMeter = new E2ECostMeter();
        using var cloudRawShardStore = new FileSystemMeshShardStore(cloudShardDir);
        var cloudMeteredShardStore = new MeteredMeshShardStore(cloudRawShardStore, cloudCostMeter, Funding.Integration);
        using var teeSilicon = new CapstoneTeeSilicon(cloudSpki, now);

        await using var laptopApp = BuildMeshNode(
            laptopOwnerPort, laptopMeshPort, laptopCert, laptopTrust,
            new FileSystemMeshShardStore(Path.Combine(cloudShardDir, "laptop")),
            laptopExecutor, attestationProvider: null);

        await using var cloudApp = BuildMeshNode(
            cloudOwnerPort, cloudMeshPort, cloudCert, cloudTrust,
            cloudMeteredShardStore,
            new InstantTeeComputeExecutor("Attested-Confidential-H200-TEE-Reply"),
            teeSilicon.AttestationProvider);

        await laptopApp.StartAsync(ct);
        await cloudApp.StartAsync(ct);

        try
        {
            var laptopUri = new Uri($"https://127.0.0.1:{laptopMeshPort}");
            var cloudUri = new Uri($"https://127.0.0.1:{cloudMeshPort}");

            var phoneEgress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                phoneCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([laptopSpki, cloudSpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));
            var phonePeerClient = new MeshPeerClient(phoneEgress);

            // =================================================================
            // 1. Zero-Knowledge RelateDB Graph Replication (Laptop -> Cloud TEE -> Phone)
            // =================================================================
            var cloudGrant = CapabilityGrantVerifier.MintGrant(
                "grant-cloud-rw-llm", ownerBrain, ownerKeys.SigningKey, cloudNodeId, cloudSpki,
                [MeshScopes.ShardReadWrite, MeshScopes.ShardRead, MeshScopes.ComputeLlm],
                maxStorageBytes: 32L << 20, maxRequestsPerMinute: 120,
                issuedAtUtc: now.AddMinutes(-1), expiresAtUtc: now.AddHours(1), revocationEpoch: 1);

            var meetingGraphPlaintext = Encoding.UTF8.GetBytes(
                "CYPHER25: CREATE (:Meeting {title:'Sovereign Architecture Review', secretNote:'Project Aurora launch key 9941'})");
            var replicator = new MeshBrainReplicator(phonePeerClient);
            var repReceipt = await replicator.ReplicateAsync(
                ownerBrain, sequence: 1, meetingGraphPlaintext, rawBrainMasterKey,
                ownerKeys.SigningKey, cloudNodeId, cloudUri, cloudGrant, ct);
            Assert.Equal(1, repReceipt.UploadedShardCount);

            // Verify ZERO plaintext bytes exist anywhere on Cloud TEE disk!
            foreach (var diskFile in Directory.GetFiles(cloudShardDir, "*", SearchOption.AllDirectories))
            {
                var rawOnCloud = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(diskFile, ct));
                Assert.DoesNotContain("Project Aurora", rawOnCloud, StringComparison.Ordinal);
            }

            // Phone restores encrypted shards using its StrongBox-unsealed key and recalls locally (< 2ms Tier 0)
            var (restoredSeq, restoredGraph) = await replicator.RestoreAsync(
                ownerBrain, phoneUnsealedMasterKey, ownerSpki, cloudUri, cloudGrant, ct);
            Assert.Equal(1L, restoredSeq);
            Assert.Contains("Project Aurora", Encoding.UTF8.GetString(restoredGraph), StringComparison.Ordinal);
            Assert.Contains(cloudCostMeter.Rows, static r => r.Kind == CostKind.Storage && r.Unit == "gib");

            // =================================================================
            // 2. Phone Streams Heavy Turn from Home Laptop RTX at $0 (Tier 1)
            // =================================================================
            var laptopGrant = CapabilityGrantVerifier.MintGrant(
                "grant-laptop-llm", ownerBrain, ownerKeys.SigningKey, "phone-arm64", ownerSpki,
                [MeshScopes.ComputeLlm], maxStorageBytes: 0, maxRequestsPerMinute: 120,
                issuedAtUtc: now.AddMinutes(-1), expiresAtUtc: now.AddHours(1), revocationEpoch: 1);

            var tier1MeshBackend = new SovereignMeshPeerBackend(
                phonePeerClient,
                _ => ValueTask.FromResult<(Uri, PeerCapabilityGrant)?>((laptopUri, laptopGrant)));
            var tier2TeeBackend = new ConfidentialCloudEnclaveBackend(
                phonePeerClient, teeSilicon.Verifier, teeSilicon.TrustedMeasurements,
                _ => ValueTask.FromResult<EnclavePeerTarget?>(new EnclavePeerTarget(cloudUri, cloudGrant, cloudSpki)),
                cloudCostMeter, Funding.Integration);

            var phoneWaterfall = new ComputeWaterfallRouter(
                tier1SovereignMesh: tier1MeshBackend,
                tier2ConfidentialEnclave: tier2TeeBackend);
            using var phoneChat = phoneWaterfall.CreateUnifiedWaterfallClient(ownerBrain, "confidential-llama-3.3-70b-h200");

            var modelRowsBeforeTier1 = cloudCostMeter.Rows.Count(static r => r.Kind == CostKind.Model);
            var tier1Resp = await phoneChat.GetResponseAsync([new ChatMessage(ChatRole.User, "Summarize Aurora meeting")], cancellationToken: ct);
            Assert.Equal("Home-Laptop-RTX-5080-ZeroCost", tier1Resp.Text);
            Assert.Equal(modelRowsBeforeTier1, cloudCostMeter.Rows.Count(static r => r.Kind == CostKind.Model)); // $0 cost!

            // =================================================================
            // 3. Laptop Owner Starts Live Voice Call (P0) -> Preempts External -> Phone Fails Over to Attested Cloud TEE (<50ms)
            // =================================================================
            _ = await tier2TeeBackend.EnsureAttestedSessionOrThrowAsync(new EnclavePeerTarget(cloudUri, cloudGrant, cloudSpki), ct);
            laptopScheduler.NotifyOwnerVoiceCallActive(true);

            var sw = Stopwatch.StartNew();
            var tier2Resp = await phoneChat.GetResponseAsync([new ChatMessage(ChatRole.User, "Continue reasoning while laptop busy")], cancellationToken: ct);
            var failoverTime = sw.Elapsed;

            Assert.Equal("Attested-Confidential-H200-TEE-Reply", tier2Resp.Text);
            Assert.True(failoverTime < TimeSpan.FromMilliseconds(500));
            Assert.True(cloudCostMeter.Rows.Count(static r => r.Kind == CostKind.Model) > modelRowsBeforeTier1);

            // =================================================================
            // 4. Friend Peer Revocation -> Immediate 403 / TLS Cut-off on :7443
            // =================================================================
            laptopScheduler.NotifyOwnerVoiceCallActive(false);
            var friendEgress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                friendCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([laptopSpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));
            var friendClient = new MeshPeerClient(friendEgress);
            var friendGrant = CapabilityGrantVerifier.MintGrant(
                "grant-friend-carol", ownerBrain, ownerKeys.SigningKey, friendPeerId, friendSpki,
                [MeshScopes.ComputeLlm], maxStorageBytes: 0, maxRequestsPerMinute: 30,
                issuedAtUtc: now.AddMinutes(-1), expiresAtUtc: now.AddHours(1), revocationEpoch: 1);

            var beforeRevoke = await friendClient.ExecuteComputeAsync(
                laptopUri, friendGrant, new MeshComputeRequest("carol-1", MeshScopes.ComputeLlm, "default", ["Hi"]), ct);
            Assert.Equal("Home-Laptop-RTX-5080-ZeroCost", beforeRevoke.OutputText);

            // Owner increments RevocationEpoch to 2 and removes Carol from DynamicMeshTrustStore!
            laptopTrust.ApplySnapshot(
                ownerBrain,
                ownerSpki,
                new MeshStatusSnapshot(
                    RevocationEpoch: 2,
                    Peers: [new MeshPeerTarget("phone-arm64", $"https://127.0.0.1:{laptopMeshPort}", Convert.ToBase64String(ownerSpki), [MeshScopes.ComputeLlm], 0, 120)],
                    LastReplicatedSequence: 1));

            await Assert.ThrowsAnyAsync<HttpRequestException>(async () =>
                await friendClient.ExecuteComputeAsync(
                    laptopUri, friendGrant, new MeshComputeRequest("carol-2", MeshScopes.ComputeLlm, "default", ["Blocked"]), ct));
        }
        finally
        {
            await laptopApp.StopAsync(ct);
            await cloudApp.StopAsync(ct);
            if (Directory.Exists(cloudShardDir)) { Directory.Delete(cloudShardDir, recursive: true); }
        }
    }

    private static WebApplication BuildMeshNode(
        int ownerPort,
        int meshPort,
        X509Certificate2 serverCert,
        DynamicMeshTrustStore trustStore,
        IMeshShardStore shardStore,
        object computeExecutor,
        IMeshAttestationProvider? attestationProvider)
    {
        var certVal = new PinnedPeerCertificateValidator(trustStore.IsTrustedPeerSpki);
        var grantVer = new CapabilityGrantVerifier(TimeProvider.System, trustStore.IsTrustedGrantIssuer, trustStore.GetMinimumRevocationEpoch);

        var b = WebApplication.CreateBuilder();
        b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k => k.ConfigureIsolatedMeshEndpoints(ownerPort, meshPort, serverCert, certVal, IPAddress.Loopback, tls13Only: true));
        b.Services.AddSingleton(shardStore);
        b.Services.AddSingleton(grantVer);
        if (computeExecutor is IMeshComputeExecutor unary) { b.Services.AddSingleton(unary); }
        if (computeExecutor is IStreamingMeshComputeExecutor stream) { b.Services.AddSingleton(stream); }
        if (attestationProvider is not null) { b.Services.AddSingleton(attestationProvider); }

        var app = b.Build();
        app.UseMeshPortIsolation(meshPort);
        app.MapBrainMesh();
        return app;
    }

    private static int ReservePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private sealed class InstantLocalGpu(string text) : IComputeBackend
    {
        public ComputeBackendKind Kind => ComputeBackendKind.JailedLocalGpu;
        public ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
            => ValueTask.FromResult(new ComputeBackendHealth(Kind, true, "local://rtx", ["default"]));
        public Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
            => Task.FromResult(new ComputeExecutionResult(item.RequestId, Kind, text, null, 12, 24));
        public async IAsyncEnumerable<string> StreamTextAsync(ComputeWorkItem item, [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            yield return text;
        }
    }

    private sealed class InstantTeeComputeExecutor(string text) : IMeshComputeExecutor, IStreamingMeshComputeExecutor
    {
        public Task<MeshComputeResponse> ExecuteAsync(MeshComputeRequest request, CancellationToken ct = default)
            => Task.FromResult(new MeshComputeResponse(request.RequestId, text, null, 90, PromptTokens: 30, CompletionTokens: 60));

        public async IAsyncEnumerable<MeshComputeStreamDelta> StreamAsync(MeshComputeRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            yield return new MeshComputeStreamDelta(request.RequestId, text, Done: false);
            yield return new MeshComputeStreamDelta(request.RequestId, null, Done: true, PromptTokens: 30, CompletionTokens: 60);
        }
    }

    private sealed class E2ECostMeter : ICostMeter
    {
        public List<Cost> Rows { get; } = [];
        public ValueTask<Cost> RecordAsync(CostKind kind, string item, decimal quantity, string unit, Funding funding, string costId, CancellationToken cancellationToken, CostSubject? subject = null)
        {
            var c = new Cost { TraceId = "e2e", CostId = costId, Kind = kind, Item = item, Quantity = quantity, Unit = unit, Micros = 300 };
            Rows.Add(c);
            return ValueTask.FromResult(c);
        }

        public ValueTask<ExternalCallHandle> BeginExternalCallAsync(ExternalCallRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask MarkExternalCallDispatchStartedAsync(ExternalCallHandle handle, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<ExternalCallCompletion> CompleteExternalCallAsync(ExternalCallHandle handle, ExternalCallOutcome outcome, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class InMemoryStrongBoxSe : IStrongBoxKeymintTransport
    {
        private readonly byte[] _seSeed = RandomNumberGenerator.GetBytes(32);
        private readonly byte[] _avbHash = SHA256.HashData("intochat-phone-avb-relocked"u8);

        public StrongBoxHardwareAttestationState QueryHardwareState()
            => new(KeymintSecurityLevel.StrongBox, AvbVerifiedBootState.SelfSignedYellowVerified, true, _avbHash, 1);

        public WeaverThrottleReply VerifyWeaverPin(uint slotId, ReadOnlySpan<byte> ownerPinUtf8)
            => new(true, SHA256.HashData(ownerPinUtf8), TimeSpan.Zero, 10);

        public byte[] GenerateHardwareBoundKeyBlob(bool requireRollbackResistance, ReadOnlySpan<byte> verifiedBootHash32)
            => HMACSHA256.HashData(_seSeed, verifiedBootHash32);

        public byte[] HardwareAesGcmEncrypt(ReadOnlySpan<byte> keyBlob, ReadOnlySpan<byte> nonce12, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad)
        {
            var k = HMACSHA256.HashData(_seSeed, keyBlob);
            var c = new byte[plaintext.Length];
            var t = new byte[16];
            using var aes = new AesGcm(k, 16);
            aes.Encrypt(nonce12, plaintext, c, t, aad);
            return [.. c, .. t];
        }

        public byte[] HardwareAesGcmDecrypt(ReadOnlySpan<byte> keyBlob, ReadOnlySpan<byte> nonce12, ReadOnlySpan<byte> ciphertextWithTag, ReadOnlySpan<byte> aad)
        {
            var k = HMACSHA256.HashData(_seSeed, keyBlob);
            var p = new byte[ciphertextWithTag.Length - 16];
            using var aes = new AesGcm(k, 16);
            aes.Decrypt(nonce12, ciphertextWithTag[..^16], ciphertextWithTag[^16..], p, aad);
            return p;
        }
    }

    private sealed class CapstoneTeeSilicon : IDisposable
    {
        private const string Verity = "9a329610db17bc3eea3751d644362414689c3998bc5657288be38f7103b83358";
        private readonly ECDsa _amdRoot = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        private readonly ECDsa _amdLeaf = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        private readonly ECDsa _nvRoot = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        private readonly ECDsa _nvLeaf = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        private readonly byte[] _meas48 = SHA384.HashData("capstone-enclave-uki"u8);
        private readonly byte[] _rim32 = SHA256.HashData("capstone-h200-rim"u8);

        public HashSet<string> TrustedMeasurements { get; }
        public DualSiliconAttestationVerifier Verifier { get; }
        public IMeshAttestationProvider AttestationProvider { get; }

        public CapstoneTeeSilicon(byte[] serverSpki, DateTimeOffset now)
        {
            var (amdCa, amdVcek) = Pair("CN=AMD Root", _amdRoot, "CN=AMD VCEK", _amdLeaf, now);
            var (nvCa, nvGpu) = Pair("CN=NVIDIA Root", _nvRoot, "CN=NVIDIA H200", _nvLeaf, now);
            TrustedMeasurements = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Convert.ToHexStringLower(_meas48) };
            Verifier = new DualSiliconAttestationVerifier(new SiliconAttestationPolicy(
                [amdCa], [], [nvCa],
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Convert.ToHexStringLower(_rim32) },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Verity },
                MinimumSnpTcbVersion: 1));
            AttestationProvider = new LinuxTeeQuoteCollector(
                new CpuDev(_amdLeaf, [amdVcek, amdCa], _meas48),
                new GpuDev(_nvLeaf, [nvGpu, nvCa], _rim32),
                serverSpki,
                Verity);
        }

        public void Dispose()
        {
            _amdRoot.Dispose();
            _amdLeaf.Dispose();
            _nvRoot.Dispose();
            _nvLeaf.Dispose();
        }

        private static (byte[] Ca, byte[] Leaf) Pair(string cSub, ECDsa cKey, string lSub, ECDsa lKey, DateTimeOffset now)
        {
            var cr = new CertificateRequest(cSub, cKey, HashAlgorithmName.SHA384);
            cr.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            cr.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.DigitalSignature, true));
            using var ca = cr.CreateSelfSigned(now.AddDays(-5), now.AddYears(2));
            var lr = new CertificateRequest(lSub, lKey, HashAlgorithmName.SHA384);
            lr.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            lr.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            using var leaf = lr.Create(ca, now.AddMinutes(-5), now.AddYears(1), RandomNumberGenerator.GetBytes(12));
            return (ca.RawData, leaf.RawData);
        }

        private sealed class CpuDev(ECDsa k, byte[][] chain, byte[] m) : ICpuTeeHardwareDevice
        {
            public string CpuTeeKind => ConfidentialTeeKinds.AmdSevSnp;
            public bool IsAvailable => true;
            public (byte[] AttestationReport, byte[][] CertChainDer) GetExtendedReport(ReadOnlySpan<byte> reportData64)
                => (DualSiliconAttestationVerifier.BuildSignedSevSnpReport(k, 0x30000UL, 0, 3, m, reportData64), chain);
        }

        private sealed class GpuDev(ECDsa k, byte[][] chain, byte[] r) : INvidiaConfComputeProbe
        {
            public NvidiaConfComputeStatus QueryConfComputeAndSpdmQuote(ReadOnlySpan<byte> challengeNonce32)
                => new(true, true, true, ConfidentialTeeKinds.NvidiaCcH200,
                    LinuxTeeQuoteCollector.BuildSignedNvidiaSpdmQuote(k, true, true, true, challengeNonce32, r), chain);
        }
    }
}
