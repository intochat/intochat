using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Tests.Integration.Mesh;

/// <summary>
/// Live two-peer Kestrel mTLS integration test proving all 4 Zero-Trust gates end-to-end:
/// 1. Unpinned mTLS client certificates are rejected during the TLS handshake.
/// 2. Dual-port Kestrel isolation keeps Owner UI routes unreachable from the Mesh mTLS port (and vice versa).
/// 3. Client-side HKDF + AES-256-GCM shard backup to a Friend's FileSystemMeshShardStore stores zero plaintext,
///    deduplicates unchanged chunks on delta sync, and restores byte-identical Brain state using only the Owner's MasterKey.
/// 4. Byte quotas (413), compute scope boundaries (403 vs 200), and RevocationEpoch bumps take effect immediately.
/// </summary>
public sealed class MeshTwoPeerEndToEndFacts
{
    [Fact]
    public async Task TwoPeersEnforceMtlsPortIsolationZeroKnowledgeBackupDeltaDeduplicationQuotaComputeAndRevocation()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        using var aliceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var bobKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var eveKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var aliceSpki = aliceKey.ExportSubjectPublicKeyInfo();
        var bobSpki = bobKey.ExportSubjectPublicKeyInfo();

        using var aliceCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(aliceKey, "alice-laptop", now, TimeSpan.FromHours(2));
        using var bobServerCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(bobKey, "bob-home-pc", now, TimeSpan.FromHours(2));
        using var eveCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(eveKey, "eve-attacker", now, TimeSpan.FromHours(2));

        var ownerPort = ReserveLoopbackPort();
        var meshPort = ReserveLoopbackPort();
        var bobStorageDir = Directory.CreateTempSubdirectory("bob-friend-mesh-cloud-").FullName;

        long minimumEpoch = 1;
        using var bobShardStore = new FileSystemMeshShardStore(bobStorageDir, hostMaxBytesPerOwner: 1024 * 1024);
        var bobInboundValidator = PinnedPeerCertificateValidator.FromPinnedSpkis([aliceSpki, bobSpki]);
        var bobGrantVerifier = new CapabilityGrantVerifier(
            TimeProvider.System,
            issuerTrustPredicate: (_, spki) => CryptographicOperations.FixedTimeEquals(spki.Span, aliceSpki),
            minimumRevocationEpochLookup: _ => minimumEpoch);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ConfigureIsolatedMeshEndpoints(ownerPort, meshPort, bobServerCert, bobInboundValidator, IPAddress.Loopback));

        builder.Services.AddSingleton<IMeshShardStore>(bobShardStore);
        builder.Services.AddSingleton(bobGrantVerifier);
        builder.Services.AddSingleton<IMeshComputeExecutor>(new StubEmbeddingExecutor());

        await using var bobApp = builder.Build();
        bobApp.UseMeshPortIsolation(meshPort);
        bobApp.MapGet("/owner/secret", () => Results.Ok("bob-private-owner-ui"));
        bobApp.MapBrainMesh();
        await bobApp.StartAsync(ct);

        try
        {
            var meshBaseUri = new Uri($"https://127.0.0.1:{meshPort}");
            var ownerBaseUri = new Uri($"http://127.0.0.1:{ownerPort}");

            // --- Gate 1 & 2a: Eve's unpinned certificate is rejected at the TLS handshake on :meshPort ---
            var eveEgress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                eveCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([bobSpki]).Validate,
                AllowLoopbackDirect: true));
            using (var eveHttp = eveEgress.Client("eve"))
            {
                await Assert.ThrowsAnyAsync<HttpRequestException>(async () =>
                    await eveHttp.GetAsync(new Uri(meshBaseUri, "/mesh/v1/manifests/brain-alice"), ct));
            }

            // --- Gate 2b: Owner UI port serves /owner/secret on loopback, while Alice's pinned mTLS connection on :meshPort gets 404 ---
            var ownerLoopbackEgress = Egress.Standalone(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
            using (var ownerHttp = ownerLoopbackEgress.Client("bob-owner"))
            {
                var ownerSecret = await ownerHttp.GetAsync(new Uri(ownerBaseUri, "/owner/secret"), ct);
                Assert.Equal(HttpStatusCode.OK, ownerSecret.StatusCode);

                var meshOnOwnerPort = await ownerHttp.GetAsync(new Uri(ownerBaseUri, "/mesh/v1/manifests/brain-alice"), ct);
                Assert.Equal(HttpStatusCode.NotFound, meshOnOwnerPort.StatusCode);
            }

            var aliceEgress = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                aliceCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([bobSpki]).Validate,
                AllowLoopbackDirect: true));
            using (var aliceRawHttp = aliceEgress.Client("alice-probe"))
            {
                var probeOwnerOnMeshPort = await aliceRawHttp.GetAsync(new Uri(meshBaseUri, "/owner/secret"), ct);
                Assert.Equal(HttpStatusCode.NotFound, probeOwnerOnMeshPort.StatusCode);
            }

            // --- Gate 4: Zero-knowledge backup + delta deduplication + byte-exact restore ---
            var alicePeerClient = new MeshPeerClient(aliceEgress, MeshPeerClient.DefaultEgressName);
            var replicator = new MeshBrainReplicator(alicePeerClient, TimeProvider.System, chunkSizeBytes: 512);
            var aliceMasterKey = RandomNumberGenerator.GetBytes(32);
            var aliceBrain = new BrainId("brain-alice");

            var backupGrant = CapabilityGrantVerifier.MintGrant(
                grantId: "grant-backup-1",
                issuerBrainId: aliceBrain,
                issuerSigningKey: aliceKey,
                subjectPeerId: "bob-home-pc",
                subjectPublicKeySpki: bobSpki,
                allowedScopes: [MeshScopes.ShardReadWrite],
                maxStorageBytes: 4096,
                maxRequestsPerMinute: 120,
                issuedAtUtc: now.AddMinutes(-1),
                expiresAtUtc: now.AddHours(1),
                revocationEpoch: 1);

            var secretText = string.Concat(Enumerable.Repeat("ALICE_PRIVATE_DIARY_ENTRY_NEVER_VISIBLE_TO_BOB|", 24));
            var snapshotV1 = Encoding.UTF8.GetBytes(secretText); // > 1024 bytes -> 3 chunks of 512B

            var receiptV1 = await replicator.ReplicateAsync(
                aliceBrain,
                sequence: 1,
                snapshotV1,
                aliceMasterKey,
                aliceKey,
                peerId: "bob-home-pc",
                meshBaseUri,
                backupGrant,
                ct);

            Assert.Equal(3, receiptV1.TotalShardCount);
            Assert.Equal(3, receiptV1.UploadedShardCount);

            // Verify ZERO plaintext exists anywhere on Bob's filesystem!
            foreach (var file in Directory.EnumerateFiles(bobStorageDir, "*", SearchOption.AllDirectories))
            {
                var rawDiskText = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file, ct));
                Assert.DoesNotContain("ALICE_PRIVATE_DIARY_ENTRY", rawDiskText, StringComparison.Ordinal);
            }

            // Re-replicating the exact same snapshot deduplicates all 3 shards (UploadedShardCount == 0)!
            var receiptV2 = await replicator.ReplicateAsync(
                aliceBrain,
                sequence: 2,
                snapshotV1,
                aliceMasterKey,
                aliceKey,
                peerId: "bob-home-pc",
                meshBaseUri,
                backupGrant,
                ct);
            Assert.Equal(3, receiptV2.TotalShardCount);
            Assert.Equal(0, receiptV2.UploadedShardCount);

            // Restore from Bob's PC using only Alice's MasterKey produces byte-identical snapshot!
            var (restoredSeq, restoredBytes) = await replicator.RestoreAsync(
                aliceBrain,
                aliceMasterKey,
                aliceSpki,
                meshBaseUri,
                backupGrant,
                ct);
            Assert.Equal(2, restoredSeq);
            Assert.Equal(snapshotV1, restoredBytes);

            // --- Gate 3a: Exceeding MaxStorageBytes (4096B) returns 413 Payload Too Large ---
            var hugeSnapshot = RandomNumberGenerator.GetBytes(6000);
            var quotaEx = await Assert.ThrowsAsync<HttpRequestException>(async () =>
                await replicator.ReplicateAsync(
                    aliceBrain,
                    sequence: 3,
                    hugeSnapshot,
                    aliceMasterKey,
                    aliceKey,
                    peerId: "bob-home-pc",
                    meshBaseUri,
                    backupGrant,
                    ct));
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, quotaEx.StatusCode);

            // --- Gate 3b: Compute scope denied (403) on backup grant, allowed (200) on explicit compute.embed grant ---
            var computeRequest = new MeshComputeRequest("req-1", MeshScopes.ComputeEmbed, "nomic-embed", ["hello mesh"]);
            var forbiddenEx = await Assert.ThrowsAsync<HttpRequestException>(async () =>
                await alicePeerClient.ExecuteComputeAsync(meshBaseUri, backupGrant, computeRequest, ct));
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenEx.StatusCode);

            var computeGrant = CapabilityGrantVerifier.MintGrant(
                grantId: "grant-compute-1",
                issuerBrainId: aliceBrain,
                issuerSigningKey: aliceKey,
                subjectPeerId: "bob-home-pc",
                subjectPublicKeySpki: bobSpki,
                allowedScopes: [MeshScopes.ComputeEmbed],
                maxStorageBytes: 0,
                maxRequestsPerMinute: 30,
                issuedAtUtc: now.AddMinutes(-1),
                expiresAtUtc: now.AddHours(1),
                revocationEpoch: 1);

            var router = new MeshComputeRouter(alicePeerClient);
            var computeResp = await router.ExecuteOnPeerAsync(meshBaseUri, computeGrant, computeRequest, ct);
            Assert.Equal("req-1", computeResp.RequestId);
            Assert.NotNull(computeResp.Embeddings);

            // --- Gate 3c: Bumping RevocationEpoch immediately invalidates existing grants with 403 Forbidden ---
            minimumEpoch = 2;
            var revokedEx = await Assert.ThrowsAsync<HttpRequestException>(async () =>
                await replicator.RestoreAsync(aliceBrain, aliceMasterKey, aliceSpki, meshBaseUri, backupGrant, ct));
            Assert.Equal(HttpStatusCode.Forbidden, revokedEx.StatusCode);
        }
        finally
        {
            await bobApp.StopAsync(CancellationToken.None);
            Directory.Delete(bobStorageDir, recursive: true);
        }
    }

    private static int ReserveLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class StubEmbeddingExecutor : IMeshComputeExecutor
    {
        public Task<MeshComputeResponse> ExecuteAsync(MeshComputeRequest request, CancellationToken ct = default)
            => Task.FromResult(new MeshComputeResponse(request.RequestId, string.Empty, [[0.25f, 0.75f]], TokensUsed: 4));
    }
}
