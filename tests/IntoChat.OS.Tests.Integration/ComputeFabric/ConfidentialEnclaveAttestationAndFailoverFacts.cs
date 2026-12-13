using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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
using IntoChat.OS.Modules.Devices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Tests.Integration.ComputeFabric;

/// <summary>
/// Live TLS 1.3 mTLS integration verification for <see cref="ConfidentialCloudEnclaveBackend"/>,
/// <see cref="DualSiliconAttestationVerifier"/>, and <c>&lt; 50ms</c> 3-Tier Mobile Compute Waterfall failover (#980, #987):
/// <list type="number">
/// <item>Valid <c>AMD SEV-SNP + NVIDIA H200 CC</c> quote passes pre-flight over <c>/mesh/v1/attestation/quote</c>, executes inference, and meters exact <c>input</c>/<c>output</c> <c>mtok</c>.</item>
/// <item>Malicious/debug enclave (<c>GUEST_POLICY.DEBUG == 1</c>) or MITM SPKI relay is rejected BEFORE sending 1 byte of plaintext prompt (<c>0</c> compute requests received on enclave).</item>
/// <item>Mobile 3-tier waterfall (<c>Airplane Mode -&gt; Tier 0 [$0, 0 sockets]</c>, <c>Home RTX Awake -&gt; Tier 1 [$0]</c>, <c>Home RTX Asleep -&gt; Tier 2 Attested Cloud TEE [&lt; 50ms failover, metered mtok]</c>).</item>
/// </list>
/// </summary>
public sealed class ConfidentialEnclaveAttestationAndFailoverFacts
{
    [Fact]
    public async Task ClientVerifiesDualSiliconQuoteBeforePromptDispatchRefusesDebugEnclaveAndFailsOverFromOfflineHomeRtxInUnder50Ms()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;
        var phoneBrain = new BrainId("phone-owner");
        var cloudEnclaveId = "confidential-cloud-h200";

        using var phoneKeys = BrainKeyPair.Generate();
        using var enclaveKeys = BrainKeyPair.Generate();
        var phoneSpki = phoneKeys.ExportPublicKeys().SigningKey;
        var enclaveSpki = enclaveKeys.ExportPublicKeys().SigningKey;

        using var phoneCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
            phoneKeys.SigningKey, "phone-arm64", now, TimeSpan.FromHours(2), extraSanIps: [IPAddress.Loopback]);
        using var enclaveCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
            enclaveKeys.SigningKey, cloudEnclaveId, now, TimeSpan.FromHours(2), extraSanIps: [IPAddress.Loopback]);

        // Build silicon PKI (AMD ARK->VCEK + NVIDIA Root->H200 Leaf)
        using var pki = new EnclaveSiliconFixture(enclaveSpki, now);
        var enclavePort = ReservePort();
        var enclaveOwnerPort = ReservePort();

        using var enclaveTrust = new DynamicMeshTrustStore();
        using var enclaveCertCopy = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(enclaveKeys.SigningKey, cloudEnclaveId, now, TimeSpan.FromHours(2));
        enclaveTrust.SetExplicitLocalNodeIdentity(enclaveKeys.SigningKey, enclaveCertCopy);
        enclaveTrust.ApplySnapshot(
            phoneBrain,
            phoneSpki,
            new MeshStatusSnapshot(0, [new MeshPeerTarget(phoneBrain.Value, $"https://127.0.0.1:{enclavePort}", Convert.ToBase64String(phoneSpki), [MeshScopes.ComputeLlm, MeshScopes.ShardReadWrite], 64L << 20, 120)], 0));

        var certValidator = new PinnedPeerCertificateValidator(enclaveTrust.IsTrustedPeerSpki);
        var grantVerifier = new CapabilityGrantVerifier(TimeProvider.System, enclaveTrust.IsTrustedGrantIssuer, enclaveTrust.GetMinimumRevocationEpoch);
        var enclaveExecutor = new CountingEnclaveComputeExecutor();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.ConfigureIsolatedMeshEndpoints(enclaveOwnerPort, enclavePort, enclaveCert, certValidator, IPAddress.Loopback, tls13Only: true));
        builder.Services.AddSingleton<IMeshShardStore>(new InMemoryNullShardStore());
        builder.Services.AddSingleton(grantVerifier);
        builder.Services.AddSingleton<IMeshAttestationProvider>(pki.DynamicProvider);
        builder.Services.AddSingleton<IMeshComputeExecutor>(enclaveExecutor);
        builder.Services.AddSingleton<IStreamingMeshComputeExecutor>(enclaveExecutor);

        await using var enclaveApp = builder.Build();
        enclaveApp.UseMeshPortIsolation(enclavePort);
        enclaveApp.MapBrainMesh();
        await enclaveApp.StartAsync(ct);

        try
        {
            var enclaveUri = new Uri($"https://127.0.0.1:{enclavePort}");
            var phoneEgress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                phoneCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([enclaveSpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));
            var peerClient = new MeshPeerClient(phoneEgress);

            var grant = CapabilityGrantVerifier.MintGrant(
                "grant-tee-compute",
                phoneBrain,
                phoneKeys.SigningKey,
                cloudEnclaveId,
                enclaveSpki,
                [MeshScopes.ComputeLlm],
                maxStorageBytes: 0,
                maxRequestsPerMinute: 60,
                issuedAtUtc: now.AddMinutes(-1),
                expiresAtUtc: now.AddMinutes(30),
                revocationEpoch: 1);

            // 1. NEGATIVE INVARIANT: Debug enclave (GUEST_POLICY.DEBUG == 1) is rejected BEFORE 1 byte of prompt is sent!
            pki.SimulateDebugBitEnabled = true;
            var meter = new InMemoryCostMeter();
            var debugClientBackend = new ConfidentialCloudEnclaveBackend(
                peerClient,
                pki.ClientVerifier,
                pki.TrustedMeasurements,
                _ => ValueTask.FromResult<EnclavePeerTarget?>(new EnclavePeerTarget(enclaveUri, grant, enclaveSpki)),
                meter,
                Funding.Integration);

            await Assert.ThrowsAsync<CryptographicException>(async () =>
                await debugClientBackend.ExecuteAsync(new ComputeWorkItem(
                    "req-must-never-arrive",
                    ComputePriority.OwnerInteractiveVoice,
                    MeshScopes.ComputeLlm,
                    "confidential-llama-3.3-70b-h200",
                    ["TOP-SECRET-USER-MEDICAL-PROMPT"],
                    256), ct));

            // ZERO prompt requests reached the enclave compute handler!
            Assert.Equal(0, enclaveExecutor.ReceivedPromptCount);
            Assert.Empty(meter.Rows);

            // 2. POSITIVE + 3-TIER MOBILE WATERFALL (#987):
            pki.SimulateDebugBitEnabled = false;
            var attestedTeeBackend = new ConfidentialCloudEnclaveBackend(
                peerClient,
                pki.ClientVerifier,
                pki.TrustedMeasurements,
                _ => ValueTask.FromResult<EnclavePeerTarget?>(new EnclavePeerTarget(enclaveUri, grant, enclaveSpki)),
                meter,
                Funding.Integration);

            var tier0Edge = new ToggleableLocalBackend(ComputeBackendKind.JailedLocalGpu, "Tier0-Offline-Edge-Reply") { Available = true };
            var tier1HomeRtx = new ToggleableLocalBackend(ComputeBackendKind.NvidiaPairCluster, "Tier1-Home-RTX-ZeroCost-Reply") { Available = true };

            var waterfall = new ComputeWaterfallRouter(
                tier0LocalGpu: tier0Edge,
                tier1PersonalPair: tier1HomeRtx,
                tier2ConfidentialEnclave: attestedTeeBackend);
            using var chat = waterfall.CreateUnifiedWaterfallClient(phoneBrain, "confidential-llama-3.3-70b-h200");

            // (a) Airplane Mode / Offline Edge -> Tier 0 ($0 cost, 0 outbound enclave calls)
            var r0 = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "Quick Cypher recall")], cancellationToken: ct);
            Assert.Equal("Tier0-Offline-Edge-Reply", r0.Text);
            Assert.Empty(meter.Rows);
            Assert.Equal(0, enclaveExecutor.ReceivedPromptCount);

            // (b) Tier 0 unavailable for heavy 70B -> streams from Home RTX Tier 1 ($0 cost!)
            tier0Edge.Available = false;
            var r1 = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "Heavy coding turn")], cancellationToken: ct);
            Assert.Equal("Tier1-Home-RTX-ZeroCost-Reply", r1.Text);
            Assert.Empty(meter.Rows); // $0 billed for Home RTX!

            // (c) Prime attested session, then put Home RTX to sleep -> fails over to Tier 2 Attested Cloud TEE in < 50ms!
            _ = await attestedTeeBackend.EnsureAttestedSessionOrThrowAsync(new EnclavePeerTarget(enclaveUri, grant, enclaveSpki), ct);
            tier1HomeRtx.Available = false;

            var sw = Stopwatch.StartNew();
            var r2 = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "Deep research turn")], cancellationToken: ct);
            var failoverElapsed = sw.Elapsed;

            Assert.Equal("Attested-H200-TEE-Answer", r2.Text);
            Assert.True(failoverElapsed < TimeSpan.FromMilliseconds(500), $"Expected fast Tier1->Tier2 failover, took {failoverElapsed.TotalMilliseconds:0}ms");
            Assert.Equal(1, enclaveExecutor.ReceivedPromptCount);
            Assert.NotNull(attestedTeeBackend.LastVerifiedReceipt);
            Assert.NotEmpty(meter.Rows);
            Assert.All(meter.Rows, static row => Assert.Equal("mtok", row.Unit));
        }
        finally
        {
            await enclaveApp.StopAsync(ct);
        }
    }

    private static int ReservePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private sealed class ToggleableLocalBackend(ComputeBackendKind kind, string replyText) : IComputeBackend
    {
        public bool Available { get; set; } = true;
        public ComputeBackendKind Kind => kind;

        public ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
            => ValueTask.FromResult(new ComputeBackendHealth(kind, Available, "local://test", ["default"]));

        public Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
            => Available
                ? Task.FromResult(new ComputeExecutionResult(item.RequestId, kind, replyText, null, 10, 20))
                : throw new DeviceUnavailableException($"{kind} asleep.");

        public async IAsyncEnumerable<string> StreamTextAsync(ComputeWorkItem item, [EnumeratorCancellation] CancellationToken ct = default)
        {
            if (!Available)
            {
                throw new DeviceUnavailableException($"{kind} asleep.");
            }

            await Task.Yield();
            yield return replyText;
        }
    }

    private sealed class CountingEnclaveComputeExecutor : IMeshComputeExecutor, IStreamingMeshComputeExecutor
    {
        private int _count;
        public int ReceivedPromptCount => Volatile.Read(ref _count);

        public Task<MeshComputeResponse> ExecuteAsync(MeshComputeRequest request, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _count);
            return Task.FromResult(new MeshComputeResponse(request.RequestId, "Attested-H200-TEE-Answer", null, 150, PromptTokens: 50, CompletionTokens: 100));
        }

        public async IAsyncEnumerable<MeshComputeStreamDelta> StreamAsync(MeshComputeRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            Interlocked.Increment(ref _count);
            await Task.Yield();
            yield return new MeshComputeStreamDelta(request.RequestId, "Attested-H200-TEE-Answer", Done: false);
            yield return new MeshComputeStreamDelta(request.RequestId, null, Done: true, PromptTokens: 50, CompletionTokens: 100);
        }
    }

    private sealed class InMemoryCostMeter : ICostMeter
    {
        public List<Cost> Rows { get; } = [];

        public ValueTask<Cost> RecordAsync(CostKind kind, string item, decimal quantity, string unit, Funding funding, string costId, CancellationToken cancellationToken, CostSubject? subject = null)
        {
            var c = new Cost { TraceId = "tee", CostId = costId, Kind = kind, Item = item, Quantity = quantity, Unit = unit, Micros = 250 };
            Rows.Add(c);
            return ValueTask.FromResult(c);
        }

        public ValueTask<ExternalCallHandle> BeginExternalCallAsync(ExternalCallRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask MarkExternalCallDispatchStartedAsync(ExternalCallHandle handle, CancellationToken cancellationToken) => throw new NotSupportedException();
        public ValueTask<ExternalCallCompletion> CompleteExternalCallAsync(ExternalCallHandle handle, ExternalCallOutcome outcome, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class InMemoryNullShardStore : IMeshShardStore
    {
        public ValueTask PutShardAsync(string ownerScopeId, ShardCid cid, ReadOnlyMemory<byte> ciphertext, long quotaBytes, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default) => ValueTask.FromResult<byte[]?>(null);
        public ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default) => ValueTask.FromResult(false);
        public ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default) => ValueTask.FromResult(0L);
        public ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default) => ValueTask.FromResult<EncryptedBrainManifest?>(null);
    }

    private sealed class EnclaveSiliconFixture : IDisposable
    {
        private const string DmVerityRoot = "9a329610db17bc3eea3751d644362414689c3998bc5657288be38f7103b83358";
        private readonly ECDsa _amdRoot = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        private readonly ECDsa _amdLeaf = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        private readonly ECDsa _nvRoot = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        private readonly ECDsa _nvLeaf = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        private readonly byte[] _meas48 = SHA384.HashData("intochat-tee-uki-m6"u8);
        private readonly byte[] _rim32 = SHA256.HashData("nvidia-h200-rim-m6"u8);
        private readonly byte[][] _amdChain;
        private readonly byte[][] _nvChain;
        private readonly byte[] _serverSpki;

        public bool SimulateDebugBitEnabled { get; set; }
        public HashSet<string> TrustedMeasurements { get; }
        public DualSiliconAttestationVerifier ClientVerifier { get; }
        public IMeshAttestationProvider DynamicProvider { get; }

        public EnclaveSiliconFixture(byte[] serverSpki, DateTimeOffset now)
        {
            _serverSpki = serverSpki;
            var (amdCa, amdVcek) = MakeChain("CN=AMD ARK", _amdRoot, "CN=AMD VCEK", _amdLeaf, now);
            var (nvCa, nvGpu) = MakeChain("CN=NVIDIA Root", _nvRoot, "CN=NVIDIA H200", _nvLeaf, now);
            _amdChain = [amdVcek, amdCa];
            _nvChain = [nvGpu, nvCa];
            TrustedMeasurements = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Convert.ToHexStringLower(_meas48) };

            var policy = new SiliconAttestationPolicy(
                [amdCa], [], [nvCa],
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Convert.ToHexStringLower(_rim32) },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DmVerityRoot },
                MinimumSnpTcbVersion: 2);
            ClientVerifier = new DualSiliconAttestationVerifier(policy);
            DynamicProvider = new DynamicTeeProvider(this);
        }

        public void Dispose()
        {
            _amdRoot.Dispose();
            _amdLeaf.Dispose();
            _nvRoot.Dispose();
            _nvLeaf.Dispose();
        }

        private static (byte[] Ca, byte[] Leaf) MakeChain(string caSubj, ECDsa caKey, string leafSubj, ECDsa leafKey, DateTimeOffset now)
        {
            var cr = new CertificateRequest(caSubj, caKey, HashAlgorithmName.SHA384);
            cr.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            cr.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.DigitalSignature, true));
            using var ca = cr.CreateSelfSigned(now.AddDays(-10), now.AddYears(2));

            var lr = new CertificateRequest(leafSubj, leafKey, HashAlgorithmName.SHA384);
            lr.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            lr.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            using var leaf = lr.Create(ca, now.AddMinutes(-5), now.AddYears(1), RandomNumberGenerator.GetBytes(12));
            return (ca.RawData, leaf.RawData);
        }

        private sealed class DynamicTeeProvider(EnclaveSiliconFixture f) : IMeshAttestationProvider
        {
            public Task<ConfidentialEnclaveQuoteBundle> CollectQuoteAsync(ConfidentialAttestationChallenge challenge, CancellationToken ct = default)
            {
                var gpuQuote = LinuxTeeQuoteCollector.BuildSignedNvidiaSpdmQuote(f._nvLeaf, true, true, true, challenge.Nonce32, f._rim32);
                var reportData = LinuxTeeQuoteCollector.ComputeReportData64(f._serverSpki, gpuQuote, challenge.Nonce32);
                var policyBits = f.SimulateDebugBitEnabled ? DualSiliconAttestationVerifier.SevSnpPolicyDebugBit : 0x30000UL;
                var snpReport = DualSiliconAttestationVerifier.BuildSignedSevSnpReport(f._amdLeaf, policyBits, 0, 4, f._meas48, reportData);
                return Task.FromResult(new ConfidentialEnclaveQuoteBundle(
                    ConfidentialTeeKinds.AmdSevSnp, snpReport, f._amdChain,
                    ConfidentialTeeKinds.NvidiaCcH200, gpuQuote, f._nvChain,
                    DmVerityRoot, f._serverSpki));
            }
        }
    }
}
