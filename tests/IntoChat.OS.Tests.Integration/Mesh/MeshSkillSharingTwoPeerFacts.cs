using System.Net;
using System.Net.Sockets;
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
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.Apps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Tests.Integration.Mesh;

/// <summary>
/// Live two-peer Kestrel <c>:7443</c> mTLS <c>.intochatskill</c> bundle exchange integration proof (#1054):
/// Peer A shares a signed <see cref="SkillBundle"/> over <c>PUT /mesh/v1/skills/{sha256}</c> via <see cref="MeshNeuron"/>;
/// Peer B downloads over <c>GET /mesh/v1/skills/{sha256}</c>, verifies SHA-256 digest &amp; rejects tampered payloads.
/// </summary>
public sealed class MeshSkillSharingTwoPeerFacts
{
    [Fact]
    public async Task TwoPeersExchangeSignedSkillBundleOver7443_AndRejectTamperedSha256()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.UtcNow;

        var brainA = new BrainId("brain-skill-peer-a");
        var brainB = new BrainId("brain-skill-peer-b");

        using var peerAKeys = BrainKeyPair.Generate();
        using var peerBKeys = BrainKeyPair.Generate();
        var peerASpki = peerAKeys.ExportPublicKeys().SigningKey;
        var peerBSpki = peerBKeys.ExportPublicKeys().SigningKey;

        using var peerACert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
            peerAKeys.SigningKey,
            "peer-a",
            now,
            TimeSpan.FromHours(1),
            extraSanIps: [IPAddress.Loopback]);
        using var peerBCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(
            peerBKeys.SigningKey,
            "peer-b",
            now,
            TimeSpan.FromHours(1),
            extraSanIps: [IPAddress.Loopback]);

        var ownerPortA = ReserveLoopbackPort();
        var meshPortA = ReserveLoopbackPort();
        var ownerPortB = ReserveLoopbackPort();
        var meshPortB = ReserveLoopbackPort();
        var shardDirA = Directory.CreateTempSubdirectory("mesh-skill-peer-a-").FullName;
        var shardDirB = Directory.CreateTempSubdirectory("mesh-skill-peer-b-").FullName;

        using var trustA = new DynamicMeshTrustStore();
        using var certACopy = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(peerAKeys.SigningKey, "peer-a", now, TimeSpan.FromHours(1));
        trustA.SetExplicitLocalNodeIdentity(peerAKeys.SigningKey, certACopy);

        using var trustB = new DynamicMeshTrustStore();
        using var certBCopy = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(peerBKeys.SigningKey, "peer-b", now, TimeSpan.FromHours(1));
        trustB.SetExplicitLocalNodeIdentity(peerBKeys.SigningKey, certBCopy);

        var peerBTargetOnA = new MeshPeerTarget(
            PeerId: brainB.Value,
            EndpointUri: $"https://127.0.0.1:{meshPortB}",
            PeerSigningSpkiBase64: Convert.ToBase64String(peerBSpki),
            AllowedScopes: [MeshScopes.ShardReadWrite, MeshScopes.ShardRead, MeshScopes.EnvelopeRelay],
            MaxStorageBytes: 32L * 1024 * 1024,
            MaxRequestsPerMinute: 120);
        var peerATargetOnB = new MeshPeerTarget(
            PeerId: brainA.Value,
            EndpointUri: $"https://127.0.0.1:{meshPortA}",
            PeerSigningSpkiBase64: Convert.ToBase64String(peerASpki),
            AllowedScopes: [MeshScopes.ShardReadWrite, MeshScopes.ShardRead, MeshScopes.EnvelopeRelay],
            MaxStorageBytes: 32L * 1024 * 1024,
            MaxRequestsPerMinute: 120);

        trustA.ApplySnapshot(brainA, peerASpki, new MeshStatusSnapshot(0, [peerBTargetOnA], 0));
        trustB.ApplySnapshot(brainB, peerBSpki, new MeshStatusSnapshot(0, [peerATargetOnB], 0));

        using var shardStoreA = new FileSystemMeshShardStore(shardDirA, hostMaxBytesPerOwner: 64L * 1024 * 1024);
        using var shardStoreB = new FileSystemMeshShardStore(shardDirB, hostMaxBytesPerOwner: 64L * 1024 * 1024);

        await using var hostA = BuildMeshSkillHost(ownerPortA, meshPortA, peerACert, trustA, shardStoreA);
        await using var hostB = BuildMeshSkillHost(ownerPortB, meshPortB, peerBCert, trustB, shardStoreB);
        await hostA.StartAsync(ct);
        await hostB.StartAsync(ct);

        try
        {
            var egressA = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                peerACert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([peerBSpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));
            var egressB = Egress.StandaloneMeshPeer(new MeshPeerOptions(
                peerBCert,
                PinnedPeerCertificateValidator.FromPinnedSpkis([peerASpki]).Validate,
                AllowLoopbackDirect: true,
                Tls13Only: true));

            var servicesA = new ServiceCollection()
                .AddSingleton(trustA)
                .AddSingleton(egressA)
                .AddSingleton(TimeProvider.System)
                .BuildServiceProvider();
            var servicesB = new ServiceCollection()
                .AddSingleton(trustB)
                .AddSingleton(egressB)
                .AddSingleton(TimeProvider.System)
                .BuildServiceProvider();

            await using var osA = TestOS.Local(o => { o.DefaultBrain = brainA; o.Services = servicesA; });
            await using var osB = TestOS.Local(o => { o.DefaultBrain = brainB; o.Services = servicesB; });
            osA.Register<MeshNeuron>();
            osB.Register<MeshNeuron>();

            var guardian = CodebaseGuardianSkill.Bundle;
            var bundleBytes = JsonSerializer.SerializeToUtf8Bytes(guardian, MarketplaceContractsJson.Default.SkillBundle);
            var wireCasHash = Convert.ToHexStringLower(SHA256.HashData(bundleBytes));
            var eval = guardian.EvalCertificate;

            var card = new MeshSharedSkillCard(
                SkillId: guardian.Manifest.SkillId,
                Publisher: guardian.Manifest.Publisher,
                Title: guardian.Manifest.Title,
                Summary: guardian.Manifest.Summary,
                Version: guardian.Manifest.Version,
                Icon: guardian.Manifest.Icon,
                CompiledHeadCount: guardian.Manifest.CompiledHeadCount,
                ZettelCount: guardian.Manifest.ZettelCount,
                RuleCount: guardian.Manifest.RuleCount,
                HeldOutPassAt1: eval.HeldOutPassAt1,
                ExpectedCalibrationError: eval.ExpectedCalibrationError,
                BundleSizeBytes: bundleBytes.LongLength,
                RequiredEntityContracts: guardian.Manifest.RequiredEntityContracts,
                Sha256: guardian.Sha256,
                BundleCasHash: wireCasHash,
                BundleJsonBase64: Convert.ToBase64String(bundleBytes),
                SourcePeerId: brainA.Value,
                SharedAtUtc: now);

            var callerA = TestCallers.Stand(osA.Edge.Person("alice", "acct-alice", brainA), Standing.Owner);
            var callerB = TestCallers.Stand(osB.Edge.Person("bob", "acct-bob", brainB), Standing.Owner);
            var meshA = osA.Get<IMesh>(new NeuronId(brainA, MeshModule.ManifestName, IMesh.DefaultKey));
            var meshB = osB.Get<IMesh>(new NeuronId(brainB, MeshModule.ManifestName, IMesh.DefaultKey));

            using (osA.Edge.Enter(callerA))
            {
                await meshA.RegisterPeer(peerBTargetOnA);

                var shareReceipt = await meshA.ShareSkillToPeer(brainB.Value, card);
                Assert.True(shareReceipt.DeliveredDirect, shareReceipt.Note);
                Assert.Equal(guardian.Sha256, shareReceipt.Sha256);

                // Confirm Peer B's FileSystemMeshShardStore holds the uploaded CAS shard.
                Assert.True(ShardCid.TryParse(wireCasHash, out var shardCid));
                Assert.True(await shardStoreB.HasShardAsync(brainA.Value, shardCid, ct));

                // Tampered Sha256 MUST be rejected on Peer A before upload.
                var tamperedCard = card with { Sha256 = new string('f', 64) };
                await Assert.ThrowsAnyAsync<Exception>(() => meshA.ShareSkillToPeer(brainB.Value, tamperedCard));

                // Make the verified bundle available on Peer A's :7443 /mesh/v1/skills/{wireCasHash} for Peer B GET pull.
                await shardStoreA.PutShardAsync(brainB.Value, shardCid, bundleBytes, 32L * 1024 * 1024, ct);
            }

            // Peer B downloads & verifies from :7443 /mesh/v1/skills/{wireCasHash} (omit inline payload to force HTTP pull).
            var downloadCard = card with { BundleJsonBase64 = null };
            using (osB.Edge.Enter(callerB))
            {
                await meshB.RegisterPeer(peerATargetOnB);

                var receiveReceipt = await meshB.ReceiveSharedSkill(downloadCard);
                Assert.True(receiveReceipt.DeliveredDirect, receiveReceipt.Note);
                Assert.Equal(guardian.Sha256, receiveReceipt.Sha256);

                var listedOnB = await meshB.ListSharedSkills();
                var storedOnB = Assert.Single(listedOnB);
                Assert.Equal(guardian.Manifest.SkillId, storedOnB.SkillId);
                Assert.Equal(guardian.Sha256, storedOnB.Sha256);
                Assert.False(string.IsNullOrWhiteSpace(storedOnB.BundleJsonBase64));

                // Peer B MUST reject a card with tampered Sha256 even when downloaded CAS shard is valid.
                await Assert.ThrowsAnyAsync<Exception>(() => meshB.ReceiveSharedSkill(downloadCard with { Sha256 = new string('a', 64) }));
            }

            // Unsigned bundle MUST be rejected even with matching compute digest.
            var unsignedBundle = guardian with
            {
                PublisherSignatureBase64 = string.Empty,
                EvalCertificate = guardian.EvalCertificate with { SignatureBase64 = string.Empty },
            };
            var unsignedBytes = JsonSerializer.SerializeToUtf8Bytes(unsignedBundle, MarketplaceContractsJson.Default.SkillBundle);
            var unsignedWireCas = Convert.ToHexStringLower(SHA256.HashData(unsignedBytes));
            var unsignedCard = card with
            {
                BundleCasHash = unsignedWireCas,
                BundleSizeBytes = unsignedBytes.LongLength,
                BundleJsonBase64 = Convert.ToBase64String(unsignedBytes),
            };
            using (osA.Edge.Enter(callerA))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => meshA.ShareSkillToPeer(brainB.Value, unsignedCard));
            }

            using (osB.Edge.Enter(callerB))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => meshB.ReceiveSharedSkill(unsignedCard));
            }

            // Signed bundle carrying a leaked secret (sk-...) or banned API MUST be rejected by BundlePrivacyAndSafetyScanner.
            var (privKey, pubKey) = SkillBundleSigning.DeriveDeterministicKeyPair("attacker-test-key");
            var leakedUnsigned = guardian with
            {
                Manifest = guardian.Manifest with
                {
                    Summary = "Leaked token sk-proj-secret1234567890abcdef and local path C:\\Users\\alice\\secrets.txt",
                },
            };
            var leakedDigest = SkillBundle.ComputeDigest(
                leakedUnsigned.Manifest,
                leakedUnsigned.CompiledHeads,
                leakedUnsigned.WeightBlobs,
                leakedUnsigned.Expertise,
                leakedUnsigned.Scripts,
                leakedUnsigned.FeatureFiles);
            var leakedBundle = SkillBundleSigning.SignBundle(
                leakedUnsigned with
                {
                    Manifest = leakedUnsigned.Manifest with { Sha256 = leakedDigest },
                    EvalCertificate = leakedUnsigned.EvalCertificate with { BundleSha256 = leakedDigest },
                    Sha256 = leakedDigest,
                },
                privKey,
                pubKey);
            var leakedBytes = JsonSerializer.SerializeToUtf8Bytes(leakedBundle, MarketplaceContractsJson.Default.SkillBundle);
            var leakedWireCas = Convert.ToHexStringLower(SHA256.HashData(leakedBytes));
            var leakedCard = card with
            {
                Summary = leakedBundle.Manifest.Summary,
                Sha256 = leakedBundle.Sha256,
                BundleCasHash = leakedWireCas,
                BundleSizeBytes = leakedBytes.LongLength,
                BundleJsonBase64 = Convert.ToBase64String(leakedBytes),
            };
            using (osA.Edge.Enter(callerA))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => meshA.ShareSkillToPeer(brainB.Value, leakedCard));
            }

            using (osB.Edge.Enter(callerB))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => meshB.ReceiveSharedSkill(leakedCard));
            }

            // Metadata-only card without inline payload and unreachable CAS shard MUST be rejected.
            var unreachableMetadataCard = card with
            {
                BundleCasHash = new string('0', 64),
                BundleJsonBase64 = null,
                SourcePeerId = "unknown-peer",
            };
            using (osB.Edge.Enter(callerB))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => meshB.ReceiveSharedSkill(unreachableMetadataCard));
            }
        }
        finally
        {
            await hostA.StopAsync(ct);
            await hostB.StopAsync(ct);
            try { Directory.Delete(shardDirA, recursive: true); } catch (IOException) { }
            try { Directory.Delete(shardDirB, recursive: true); } catch (IOException) { }
        }
    }

    private static WebApplication BuildMeshSkillHost(
        int ownerPort,
        int meshPort,
        System.Security.Cryptography.X509Certificates.X509Certificate2 cert,
        DynamicMeshTrustStore trust,
        FileSystemMeshShardStore shardStore)
    {
        var certValidator = new PinnedPeerCertificateValidator(trust.IsTrustedPeerSpki);
        var grantVerifier = new CapabilityGrantVerifier(TimeProvider.System, trust.IsTrustedGrantIssuer, trust.GetMinimumRevocationEpoch);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ConfigureIsolatedMeshEndpoints(
                ownerPort,
                meshPort,
                cert,
                certValidator,
                IPAddress.Loopback,
                tls13Only: true));
        builder.Services.AddSingleton<IMeshShardStore>(shardStore);
        builder.Services.AddSingleton(grantVerifier);

        var app = builder.Build();
        app.UseMeshPortIsolation(meshPort);
        app.MapBrainMesh(maxShardBytes: SkillBundle.MaxBundleBytes);
        MeshSkillEndpoints.Map(app, TimeProvider.System, SkillBundle.MaxBundleBytes);
        return app;
    }

    private static int ReserveLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
