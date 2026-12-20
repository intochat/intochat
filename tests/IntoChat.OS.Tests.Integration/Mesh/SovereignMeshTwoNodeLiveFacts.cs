using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http.Mesh;
using DigitalBrain.Testing;
using IntoChat.ComputeFabric;
using IntoChat.ComputeFabric.Domain;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Host.Devices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Tests.Integration.Mesh;

/// <summary>
/// Live two-node Kestrel <c>:7443</c> TLS 1.3 Mutual TLS integration verification (#906–#909, #913, #915, #916, #901):
/// <list type="number">
/// <item>Node B streams live LLM tokens from Node A over <c>POST /mesh/v1/compute/stream</c> (<c>application/x-ndjson</c>), and starting an owner Ino voice call on Node A mid-stream immediately preempts the stream with <c>{ "done": true, "preemptedByOwner": true }</c>!</item>
/// <item><see cref="ContinuousMeshBackupCoordinator"/> pads snapshots to 4 KiB boundaries, replicates 1 MiB convergent <see cref="ZeroKnowledgeShardSealer"/> chunks to Node A, deduplicates unchanged chunks (<c>UploadedDeltaShards == 0</c> on repeat, <c>== 1</c> when only 1 chunk changes), and pauses during active voice calls.</item>
/// <item>Serverless P2P <see cref="MeshDirectEnvelopeTransport"/> delivers E2EE <see cref="BrainEnvelope"/> messages directly over <c>:7443 /mesh/v1/envelopes</c> to <see cref="BrainEnvelopeReceiver"/> and returns the sealed reply.</item>
/// <item><see cref="MeshHttpEndpoints.UseMeshPortIsolation"/> blocks <c>/</c> and <c>/brains/owner/act</c> with <c>404 NotFound</c> on the Mesh port before auth/Day-0 bootstrap, while <c>/mesh/v1/*</c> returns <c>404</c> on the Owner port.</item>
/// <item>Adversarial HTTP fuzzing: unpinned P-256 client cert fails TLS 1.3 handshake, malformed JSON returns <c>400 BadRequest</c> (never <c>500</c>), oversized shard returns <c>413</c>, rate limit overrun returns <c>429</c>, and <see cref="DynamicMeshTrustStore"/> peer revocation immediately turns Node B's next call into <c>403 Forbidden</c> / TLS denial (<c>0 ms</c> lag).</item>
/// </list>
/// </summary>
public sealed class SovereignMeshTwoNodeLiveFacts
{
    [Fact]
    public async Task TwoLiveNodesVerifyStreamingPreemption4KiBDedupBackupDirectP2PEnvelopesPortIsolationAndZeroLagRevocation()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var brainAlice = new BrainId("brain-node-alice");
        var brainBob = new BrainId("brain-node-bob");

        using var aliceBrainKeys = BrainKeyPair.Generate();
        using var bobBrainKeys = BrainKeyPair.Generate();
        using var eveKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var aliceSigningKey = aliceBrainKeys.SigningKey;
        var bobSigningKey = bobBrainKeys.SigningKey;
        var alicePublicKeys = aliceBrainKeys.ExportPublicKeys();
        var bobPublicKeys = bobBrainKeys.ExportPublicKeys();
        var aliceSpki = alicePublicKeys.SigningKey;
        var bobSpki = bobPublicKeys.SigningKey;

        using var aliceCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
            aliceSigningKey,
            "node-alice",
            now,
            TimeSpan.FromHours(2),
            extraSanIps: [IPAddress.Loopback]);
        using var bobCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
            bobSigningKey,
            "node-bob",
            now,
            TimeSpan.FromHours(2),
            extraSanIps: [IPAddress.Loopback]);
        using var eveCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
            eveKey,
            "eve-unpinned",
            now,
            TimeSpan.FromHours(2));

        var nodeAOwnerPort = ReserveLoopbackPort();
        var nodeAMeshPort = ReserveLoopbackPort();
        var nodeAShardDir = Directory.CreateTempSubdirectory("sovereign-nodeA-shards-").FullName;

        using var nodeATrust = new DynamicMeshTrustStore();
        using var nodeATrustCertCopy = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(aliceSigningKey, "node-alice", now, TimeSpan.FromHours(2));
        nodeATrust.SetExplicitLocalNodeIdentity(aliceSigningKey, nodeATrustCertCopy);

        // Hydrate Node A's DynamicMeshTrustStore with Bob as a trusted Mesh peer & Friend issuer
        var bobPeerEntryOnA = new MeshPeerTarget(
            PeerId: brainBob.Value,
            EndpointUri: $"https://127.0.0.1:{nodeAMeshPort}",
            PeerSigningSpkiBase64: Convert.ToBase64String(bobSpki),
            AllowedScopes: [MeshScopes.ShardReadWrite, MeshScopes.ComputeLlm, MeshScopes.EnvelopeRelay],
            MaxStorageBytes: 8L * 1024 * 1024,
            MaxRequestsPerMinute: 120);
        nodeATrust.ApplySnapshot(
            brainAlice,
            aliceSpki,
            new MeshStatusSnapshot(RevocationEpoch: 0, Peers: [bobPeerEntryOnA], LastReplicatedSequence: 0));

        using var nodeAShardStore = new FileSystemMeshShardStore(nodeAShardDir, hostMaxBytesPerOwner: 16L * 1024 * 1024);
        var nodeACertValidator = new PinnedPeerCertificateValidator(nodeATrust.IsTrustedPeerSpki);
        var nodeAGrantVerifier = new CapabilityGrantVerifier(
            TimeProvider.System,
            nodeATrust.IsTrustedGrantIssuer,
            nodeATrust.GetMinimumRevocationEpoch);

        // Node A ComputeFabric scheduler + controllable streaming local GPU backend for live voice-preemption proof
        var thermalGate = new ThermalBatteryGate(new NvmlAndPowerTelemetryProbe(
            gpuOverride: static () => new GpuLiveTelemetry("RTX 5090", 32L << 30, 4L << 30, 54, 120.0, IsSleepingD3Cold: false),
            powerOverride: static () => new PowerSupplyTelemetry(OnAcPower: true, BatteryPercent: null, IsDischarging: false)));
        var nodeAScheduler = new LocalPriorityScheduler(thermalGate, maxConcurrentGpuSlots: 1)
        {
            ActivePolicy = new GpuSharePolicy(AllowPersonalPairCluster: true, AllowMeshFriendLending: true, PauseDuringOwnerVoiceCall: true),
        };
        var tokenGateBackend = new GatedStreamingGpuBackend(nodeAScheduler);
        var nodeAComputeExecutor = new ComputeFabricMeshExecutor(
            nodeAScheduler,
            thermalGate,
            tokenGateBackend,
            () => nodeAScheduler.ActivePolicy);

        // Node A BrainEnvelopeReceiver for direct serverless P2P Friend chat over :7443 /mesh/v1/envelopes
        await using var testOs = TestOS.Local();
        var receivedCalls = new List<(NeuronId Target, string Method, string? CallerAccount)>();
        var nodeAEnvelopeReceiver = new BrainEnvelopeReceiver(
            localBrain: brainAlice,
            localKeys: aliceBrainKeys,
            keyLookup: sender => sender == brainBob ? bobPublicKeys : null,
            edge: testOs.Edge,
            invoke: (target, call, _) =>
            {
                var callerAccount = (testOs.Callers.Current?.Actor as Actor.Person)?.Account;
                receivedCalls.Add((target, call.Method, callerAccount));
                return Task.FromResult<JsonElement?>(JsonDocument.Parse("\"direct-p2p-friend-ack\"").RootElement.Clone());
            });

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ConfigureIsolatedMeshEndpoints(
                nodeAOwnerPort,
                nodeAMeshPort,
                aliceCert,
                nodeACertValidator,
                IPAddress.Loopback,
                tls13Only: true));

        builder.Services.AddSingleton<IMeshShardStore>(nodeAShardStore);
        builder.Services.AddSingleton(nodeAGrantVerifier);
        builder.Services.AddSingleton<IMeshComputeExecutor>(nodeAComputeExecutor);
        builder.Services.AddSingleton<IStreamingMeshComputeExecutor>(nodeAComputeExecutor);
        builder.Services.AddSingleton(nodeAEnvelopeReceiver);
        builder.Services.AddSingleton<IBrainEnvelopeReceiver>(nodeAEnvelopeReceiver);

        await using var nodeAApp = builder.Build();
        // UseMeshPortIsolation runs strictly FIRST before any Day-0 bootstrap or Owner routes!
        nodeAApp.UseMeshPortIsolation(nodeAMeshPort);
        nodeAApp.MapGet("/", () => Results.Ok("owner-day0-shell"));
        nodeAApp.MapPost("/brains/owner/act", () => Results.Ok("owner-brain-surface"));
        nodeAApp.MapBrainMesh(maxShardBytes: 2L * 1024 * 1024);
        await nodeAApp.StartAsync(ct);

        try
        {
            var nodeAMeshUri = new Uri($"https://127.0.0.1:{nodeAMeshPort}");
            var nodeAOwnerUri = new Uri($"http://127.0.0.1:{nodeAOwnerPort}");

            // Node B outbound mTLS Egress pinned to Node A's P-256 SPKI
            var bobEgress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                bobCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([aliceSpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));
            var bobPeerClient = new MeshPeerClient(bobEgress);

            // =========================================================================
            // 1. PORT ISOLATION & UNPINNED TLS 1.3 HANDSHAKE REJECTION
            // =========================================================================
            var eveEgress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                eveCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([aliceSpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));
            using (var eveHttp = eveEgress.Client("eve"))
            {
                await Assert.ThrowsAnyAsync<HttpRequestException>(async () =>
                    await eveHttp.GetAsync(new Uri(nodeAMeshUri, "/mesh/v1/manifests/brain-node-bob"), ct));
            }

            using (var bobHttp = bobEgress.Client("bob-raw"))
            {
                // Mesh port (:7443) returns 404 for "/" and "/brains/owner/act" before any Owner surface!
                var rootOnMesh = await bobHttp.GetAsync(new Uri(nodeAMeshUri, "/"), ct);
                Assert.Equal(HttpStatusCode.NotFound, rootOnMesh.StatusCode);

                using var emptyPost = new StringContent("{}", Encoding.UTF8, "application/json");
                var ownerActOnMesh = await bobHttp.PostAsync(new Uri(nodeAMeshUri, "/brains/owner/act"), emptyPost, ct);
                Assert.Equal(HttpStatusCode.NotFound, ownerActOnMesh.StatusCode);
            }

            var loopbackEgress = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
            using (var ownerHttp = loopbackEgress.Client("alice-owner"))
            {
                Assert.Equal(HttpStatusCode.OK, (await ownerHttp.GetAsync(new Uri(nodeAOwnerUri, "/"), ct)).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await ownerHttp.GetAsync(new Uri(nodeAOwnerUri, "/mesh/v1/manifests/brain-node-bob"), ct)).StatusCode);
            }

            // =========================================================================
            // 2. STREAMING /mesh/v1/compute/stream + LIVE OWNER VOICE CALL PREEMPTION
            // =========================================================================
            var computeGrant = CapabilityGrantVerifier.MintGrant(
                grantId: "bob-stream-compute-1",
                issuerBrainId: brainAlice,
                issuerSigningKey: aliceSigningKey,
                subjectPeerId: brainBob.Value,
                subjectPublicKeySpki: bobSpki,
                allowedScopes: [MeshScopes.ComputeLlm],
                maxStorageBytes: 0,
                maxRequestsPerMinute: 60,
                issuedAtUtc: now.AddMinutes(-1),
                expiresAtUtc: now.AddMinutes(30),
                revocationEpoch: 1);

            tokenGateBackend.PreparePausedAfterFirstToken();
            var streamReq = new MeshComputeRequest("req-stream-preempt", MeshScopes.ComputeLlm, "qwen3.5:32b", ["Explain Sovereign OS"]);
            var receivedDeltas = new List<MeshComputeStreamDelta>();

            var streamTask = Task.Run(async () =>
            {
                await foreach (var delta in bobPeerClient.StreamComputeAsync(nodeAMeshUri, computeGrant, streamReq, ct))
                {
                    receivedDeltas.Add(delta);
                    if (!delta.Done && delta.TextDelta == "Token-1 ")
                    {
                        // Mid-stream: Node A's owner starts an Ino live voice call!
                        nodeAScheduler.NotifyOwnerVoiceCallActive(true);
                    }
                }
            }, ct);

            await streamTask;
            nodeAScheduler.NotifyOwnerVoiceCallActive(false);

            Assert.Contains(receivedDeltas, static d => d.TextDelta == "Token-1 " && !d.Done);
            var finalDelta = Assert.Single(receivedDeltas, static d => d.Done);
            Assert.True(finalDelta.PreemptedByOwner);

            // =========================================================================
            // 3. CONTINUOUS 4 KiB PADDED + 1 MiB CONVERGENT DEDUP BACKUP
            // =========================================================================
            var replicator = new MeshBrainReplicator(bobPeerClient, TimeProvider.System, chunkSizeBytes: 1024 * 1024);
            var voiceActiveFlag = false;
            var backupCoordinator = new ContinuousMeshBackupCoordinator(
                replicator,
                TimeProvider.System,
                isVoiceCallActive: () => voiceActiveFlag);

            var bobMasterKey = RandomNumberGenerator.GetBytes(32);
            var bobBackupTarget = new MeshPeerTarget(
                PeerId: brainAlice.Value,
                EndpointUri: nodeAMeshUri.AbsoluteUri,
                PeerSigningSpkiBase64: Convert.ToBase64String(aliceSpki),
                AllowedScopes: [MeshScopes.ShardReadWrite],
                MaxStorageBytes: 8L * 1024 * 1024,
                MaxRequestsPerMinute: 120);

            // Pause check during active voice call
            voiceActiveFlag = true;
            var pausedTick = await backupCoordinator.RunIncrementalCheckpointAsync(
                brainBob,
                new byte[5000],
                bobMasterKey,
                bobSigningKey,
                [bobBackupTarget],
                ct: ct);
            Assert.True(pausedTick.SkippedDueToVoiceOrMeteredNetwork);
            voiceActiveFlag = false;

            // 1.5 MiB database snapshot -> padded to 4 KiB multiple -> 2 shards (1 MiB + ~0.5 MiB)
            var dbSnapshotV1 = new byte[(1024 * 1024) + 500_123];
            RandomNumberGenerator.Fill(dbSnapshotV1);

            var tick1 = await backupCoordinator.RunIncrementalCheckpointAsync(
                brainBob,
                dbSnapshotV1,
                bobMasterKey,
                bobSigningKey,
                [bobBackupTarget],
                ct: ct);
            Assert.Equal(1, tick1.ReplicatedPeerCount);
            Assert.Equal(0, tick1.PaddedSnapshotBytes % ContinuousMeshBackupCoordinator.BlockAlignmentBytes);
            Assert.Equal(2, tick1.TotalShards);
            Assert.Equal(2, tick1.UploadedDeltaShards);

            // Tick 2 with identical snapshot -> 0 shards uploaded!
            var tick2 = await backupCoordinator.RunIncrementalCheckpointAsync(
                brainBob,
                dbSnapshotV1,
                bobMasterKey,
                bobSigningKey,
                [bobBackupTarget],
                ct: ct);
            Assert.Equal(2, tick2.TotalShards);
            Assert.Equal(0, tick2.UploadedDeltaShards);

            // Tick 3 mutating ONLY 1 byte in chunk #2 (offset 1.2 MiB) -> chunk #1 is deduplicated via HEAD, only 1 delta shard uploaded!
            var dbSnapshotV2 = (byte[])dbSnapshotV1.Clone();
            dbSnapshotV2[(1024 * 1024) + 128] ^= 0x5A;
            var tick3 = await backupCoordinator.RunIncrementalCheckpointAsync(
                brainBob,
                dbSnapshotV2,
                bobMasterKey,
                bobSigningKey,
                [bobBackupTarget],
                ct: ct);
            Assert.Equal(2, tick3.TotalShards);
            Assert.Equal(1, tick3.UploadedDeltaShards);

            // Full round-trip restore + 4 KiB unpad recovers exact 1,548,703-byte dbSnapshotV2
            var restoreGrant = CapabilityGrantVerifier.MintGrant(
                grantId: "bob-restore-1",
                issuerBrainId: brainBob,
                issuerSigningKey: bobSigningKey,
                subjectPeerId: brainAlice.Value,
                subjectPublicKeySpki: aliceSpki,
                allowedScopes: [MeshScopes.ShardRead],
                maxStorageBytes: 8L * 1024 * 1024,
                maxRequestsPerMinute: 120,
                issuedAtUtc: now.AddMinutes(-1),
                expiresAtUtc: now.AddMinutes(15),
                revocationEpoch: 0);
            var restoredTuple = await replicator.RestoreAsync(brainBob, bobMasterKey, bobSpki, nodeAMeshUri, restoreGrant, ct);
            var restoredExact = ContinuousMeshBackupCoordinator.UnpadFrom4KiBBlockBoundary(restoredTuple.PlaintextSnapshot);
            Assert.Equal(dbSnapshotV2, restoredExact);

            // =========================================================================
            // 4. SERVERLESS P2P /mesh/v1/envelopes DIRECT FRIEND BRAIN INVOCATION
            // =========================================================================
            using var bobTrust = new DynamicMeshTrustStore();
            using var bobTrustCertCopy = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(bobSigningKey, "node-bob", now, TimeSpan.FromHours(2));
            bobTrust.SetExplicitLocalNodeIdentity(bobSigningKey, bobTrustCertCopy);
            bobTrust.ApplySnapshot(
                brainBob,
                bobSpki,
                new MeshStatusSnapshot(
                    RevocationEpoch: 0,
                    Peers:
                    [
                        new MeshPeerTarget(
                            PeerId: brainAlice.Value,
                            EndpointUri: nodeAMeshUri.AbsoluteUri,
                            PeerSigningSpkiBase64: Convert.ToBase64String(aliceSpki),
                            AllowedScopes: [MeshScopes.EnvelopeRelay],
                            MaxStorageBytes: 0,
                            MaxRequestsPerMinute: 120),
                    ],
                    LastReplicatedSequence: 0));

            var directP2P = new MeshDirectEnvelopeTransport(bobTrust, bobPeerClient);
            Assert.True(directP2P.HasDirectMeshRoute(brainAlice));

            var p2pTransport = new SealedRelayBrainTransport(
                localBrain: brainBob,
                localKeys: bobBrainKeys,
                keyLookup: target => target == brainAlice ? alicePublicKeys : null,
                callers: testOs.Callers,
                relay: async (envelope, token) =>
                    await directP2P.TryDeliverDirectAsync(envelope, token)
                    ?? throw new InvalidOperationException("Expected direct :7443 P2P envelope delivery."));

            using (testOs.Edge.Enter(testOs.Edge.Person("bob-principal", "bob-account", brainBob)))
            {
                var targetNeuron = new NeuronId(brainAlice, "friends-inbox", "main");
                var arg0 = JsonDocument.Parse("\"hello-serverless-p2p\"").RootElement.Clone();
                var replyJson = await p2pTransport.InvokeRemoteAsync(
                    targetNeuron,
                    new RuntimeInvocation("friends-inbox", "IFriendInbox", "main", "DeliverMessage", [arg0]),
                    ct);

                Assert.NotNull(replyJson);
                Assert.Equal("direct-p2p-friend-ack", replyJson!.Value.GetString());
            }

            var recorded = Assert.Single(receivedCalls);
            Assert.Equal("DeliverMessage", recorded.Method);
            Assert.Equal("bob-account", recorded.CallerAccount);

            // =========================================================================
            // 5. ADVERSARIAL HTTP FUZZING (400 / 413 / 429) & ZERO-LAG REVOCATION (403)
            // =========================================================================
            var fuzzGrant = CapabilityGrantVerifier.MintGrant(
                grantId: "bob-fuzz-all-scopes",
                issuerBrainId: brainAlice,
                issuerSigningKey: aliceSigningKey,
                subjectPeerId: brainBob.Value,
                subjectPublicKeySpki: bobSpki,
                allowedScopes: [MeshScopes.ComputeLlm, MeshScopes.EnvelopeRelay, MeshScopes.ShardReadWrite],
                maxStorageBytes: 1024 * 1024,
                maxRequestsPerMinute: 60,
                issuedAtUtc: now.AddMinutes(-1),
                expiresAtUtc: now.AddMinutes(30),
                revocationEpoch: 1);

            using (var bobHttp = bobEgress.Client("bob-fuzz"))
            {
                // Malformed JSON on /mesh/v1/compute/execute, /compute/stream, /envelopes, /manifests -> 400 BadRequest (NEVER 500!)
                foreach (var (method, path) in new[]
                {
                    (HttpMethod.Post, "/mesh/v1/compute/execute"),
                    (HttpMethod.Post, "/mesh/v1/compute/stream"),
                    (HttpMethod.Post, "/mesh/v1/envelopes"),
                    (HttpMethod.Put, $"/mesh/v1/manifests/{brainAlice.Value}"),
                })
                {
                    using var badReq = new HttpRequestMessage(method, new Uri(nodeAMeshUri, path))
                    {
                        Content = new StringContent("{not-valid-json", Encoding.UTF8, "application/json"),
                    };
                    badReq.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(fuzzGrant));
                    using var badResp = await bobHttp.SendAsync(badReq, ct);
                    Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
                }

                // Oversized shard (> 2 MiB maxShardBytes) -> 413 Payload Too Large
                var bigShard = new byte[(2 * 1024 * 1024) + 1024];
                var bigCid = ShardCid.Compute(bigShard);
                var rwGrant = CapabilityGrantVerifier.MintGrant(
                    grantId: "bob-oversized",
                    issuerBrainId: brainBob,
                    issuerSigningKey: bobSigningKey,
                    subjectPeerId: brainAlice.Value,
                    subjectPublicKeySpki: aliceSpki,
                    allowedScopes: [MeshScopes.ShardReadWrite],
                    maxStorageBytes: 16L * 1024 * 1024,
                    maxRequestsPerMinute: 60,
                    issuedAtUtc: now.AddMinutes(-1),
                    expiresAtUtc: now.AddMinutes(10),
                    revocationEpoch: 0);
                using var putBig = new HttpRequestMessage(HttpMethod.Put, new Uri(nodeAMeshUri, $"/mesh/v1/shards/{bigCid.Value}"))
                {
                    Content = new ByteArrayContent(bigShard),
                };
                putBig.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                putBig.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(rwGrant));
                using var bigResp = await bobHttp.SendAsync(putBig, ct);
                Assert.Equal(HttpStatusCode.RequestEntityTooLarge, bigResp.StatusCode);

                // Rate limit overrun (maxRequestsPerMinute = 1) -> 2nd call returns 429 Too Many Requests
                var tightRateGrant = CapabilityGrantVerifier.MintGrant(
                    grantId: "bob-rate-1rpm",
                    issuerBrainId: brainBob,
                    issuerSigningKey: bobSigningKey,
                    subjectPeerId: brainAlice.Value,
                    subjectPublicKeySpki: aliceSpki,
                    allowedScopes: [MeshScopes.ShardRead],
                    maxStorageBytes: 0,
                    maxRequestsPerMinute: 1,
                    issuedAtUtc: now.AddMinutes(-1),
                    expiresAtUtc: now.AddMinutes(10),
                    revocationEpoch: 0);
                var probeCid = ShardCid.Compute("probe"u8);
                for (var attempt = 1; attempt <= 2; attempt++)
                {
                    using var headReq = new HttpRequestMessage(HttpMethod.Head, new Uri(nodeAMeshUri, $"/mesh/v1/shards/{probeCid.Value}"));
                    headReq.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(tightRateGrant));
                    using var headResp = await bobHttp.SendAsync(headReq, ct);
                    Assert.Equal(attempt == 1 ? HttpStatusCode.NotFound : HttpStatusCode.TooManyRequests, headResp.StatusCode);
                }

                // Zero-lag DynamicMeshTrustStore epoch bump (0 -> 2): Bob's existing computeGrant (epoch 1) IMMEDIATELY fails with 403 Forbidden!
                nodeATrust.UpdateMeshStateOnly(
                    brainAlice,
                    new MeshStatusSnapshot(RevocationEpoch: 2, Peers: [bobPeerEntryOnA], LastReplicatedSequence: 0));

                var unaryReq = new MeshComputeRequest("req-after-revoke", MeshScopes.ComputeLlm, "qwen3.5:32b", ["hi"]);
                using var revokedCompute = new HttpRequestMessage(HttpMethod.Post, new Uri(nodeAMeshUri, "/mesh/v1/compute/execute"))
                {
                    Content = new StringContent(JsonSerializer.Serialize(unaryReq, MeshJsonContext.Default.MeshComputeRequest), Encoding.UTF8, "application/json"),
                };
                revokedCompute.Headers.TryAddWithoutValidation(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(computeGrant));
                using var revokedResp = await bobHttp.SendAsync(revokedCompute, ct);
                Assert.Equal(HttpStatusCode.Forbidden, revokedResp.StatusCode);
            }
        }
        finally
        {
            await nodeAApp.StopAsync(CancellationToken.None);
            Directory.Delete(nodeAShardDir, recursive: true);
        }
    }

    private static int ReserveLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class GatedStreamingGpuBackend(LocalPriorityScheduler scheduler) : IComputeBackend
    {
        private TaskCompletionSource? _holdAfterFirstToken;

        public ComputeBackendKind Kind => ComputeBackendKind.JailedLocalGpu;

        public void PreparePausedAfterFirstToken()
            => _holdAfterFirstToken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<ComputeBackendHealth> ProbeAsync(CancellationToken ct = default)
            => ValueTask.FromResult(new ComputeBackendHealth(Kind, Reachable: true, "http://10.254.0.2:11435", ["qwen3.5:32b"]));

        public Task<ComputeExecutionResult> ExecuteAsync(ComputeWorkItem item, CancellationToken ct = default)
            => Task.FromResult(new ComputeExecutionResult(item.RequestId, Kind, "ok", null, 2, 2));

        public async IAsyncEnumerable<string> StreamTextAsync(
            ComputeWorkItem item,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            using var lease = await scheduler.AcquireAsync(item.Priority, item.EstimatedVramBytes, ct).ConfigureAwait(false);
            yield return "Token-1 ";

            if (_holdAfterFirstToken is { } gate)
            {
                await gate.Task.WaitAsync(lease.ExecutionToken).ConfigureAwait(false);
            }

            yield return "Token-2";
        }
    }
}
