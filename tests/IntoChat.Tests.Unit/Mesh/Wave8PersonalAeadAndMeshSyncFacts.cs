using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Capabilities.Mesh;
using IntoChat.Host.Mesh;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.Cloud.Mesh;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace IntoChat.Tests.Unit.Mesh;

public sealed class Wave8PersonalAeadAndMeshSyncFacts
{
    private static readonly DateTimeOffset FixedCreatedAtUtc = new(2026, 4, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PersonalAeadV2_BuildAssociatedData_MatchesCanonicalFormat()
    {
        var brainId = BrainId.Parse("brain-alpha");
        var ad = PersonalAeadV2.BuildAssociatedData(brainId, sequence: 42, revocationEpoch: 3, streamKey: "chat/main");
        Assert.Equal("personal-aead-v2|brain-alpha|42|3|chat/main", ad);
    }

    [Fact]
    public void PersonalAeadV2_SealAndOpen_RoundTripsWithVersion2AndRejectsTampering()
    {
        var masterKey = Aead.NewKey();
        var brainId = BrainId.Parse("brain-alpha");
        var plaintext = Encoding.UTF8.GetBytes("wave8-personal-delta-payload");

        var sealedBytes = PersonalAeadV2.Seal(masterKey, brainId, sequence: 7, revocationEpoch: 2, streamKey: "notes/default", plaintext);
        Assert.Equal(Aead.Version, sealedBytes[0]);

        var opened = PersonalAeadV2.Open(masterKey, brainId, sequence: 7, revocationEpoch: 2, streamKey: "notes/default", sealedBytes);
        Assert.Equal(plaintext, opened);

        // Wrong sequence, epoch, streamKey, brainId, or tampered byte must fail AEAD verification.
        Assert.Throws<AuthenticationTagMismatchException>(() =>
            PersonalAeadV2.Open(masterKey, brainId, sequence: 8, revocationEpoch: 2, streamKey: "notes/default", sealedBytes));
        Assert.Throws<AuthenticationTagMismatchException>(() =>
            PersonalAeadV2.Open(masterKey, brainId, sequence: 7, revocationEpoch: 3, streamKey: "notes/default", sealedBytes));
        Assert.Throws<AuthenticationTagMismatchException>(() =>
            PersonalAeadV2.Open(masterKey, brainId, sequence: 7, revocationEpoch: 2, streamKey: "notes/other", sealedBytes));
        Assert.Throws<AuthenticationTagMismatchException>(() =>
            PersonalAeadV2.Open(masterKey, BrainId.Parse("brain-beta"), sequence: 7, revocationEpoch: 2, streamKey: "notes/default", sealedBytes));

        var tampered = sealedBytes.ToArray();
        tampered[^1] ^= 0xFF;
        Assert.Throws<AuthenticationTagMismatchException>(() =>
            PersonalAeadV2.Open(masterKey, brainId, sequence: 7, revocationEpoch: 2, streamKey: "notes/default", tampered));
    }

    [Fact]
    public void PersonalAeadV2_DeriveEpochKey_RotatesPerEpochAndBrain()
    {
        var masterKey = Aead.NewKey();
        var brainA = BrainId.Parse("brain-alpha");
        var brainB = BrainId.Parse("brain-beta");

        var keyA0 = PersonalAeadV2.DeriveEpochKey(masterKey, brainA, revocationEpoch: 0);
        var keyA1 = PersonalAeadV2.DeriveEpochKey(masterKey, brainA, revocationEpoch: 1);
        var keyB0 = PersonalAeadV2.DeriveEpochKey(masterKey, brainB, revocationEpoch: 0);

        Assert.Equal(Aead.KeySize, keyA0.Length);
        Assert.NotEqual(keyA0, keyA1);
        Assert.NotEqual(keyA0, keyB0);
    }

    [Fact]
    public async Task FileSystemMeshShardStore_PutGetQuotaAndAtomicWrite_WorksEndToEnd()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-mesh-store-{Guid.NewGuid():N}");
        try
        {
            var store = new FileSystemMeshShardStore(tempRoot);
            const string scope = "owner:scope/alpha";

            var shard1Bytes = Encoding.UTF8.GetBytes("encrypted-shard-one");
            var shard1Cid = ShardCid.Compute(shard1Bytes);

            Assert.False(await store.HasShardAsync(scope, shard1Cid, ct));
            Assert.Null(await store.GetShardAsync(scope, shard1Cid, ct));
            Assert.Equal(0L, await store.GetUsedBytesAsync(scope, ct));

            await store.PutShardAsync(scope, shard1Cid, shard1Bytes, quotaBytes: shard1Bytes.Length + 10, ct);
            Assert.True(await store.HasShardAsync(scope, shard1Cid, ct));
            Assert.Equal(shard1Bytes, await store.GetShardAsync(scope, shard1Cid, ct));
            Assert.Equal(shard1Bytes.Length, await store.GetUsedBytesAsync(scope, ct));

            // Idempotent re-put does not double-charge quota.
            await store.PutShardAsync(scope, shard1Cid, shard1Bytes, quotaBytes: shard1Bytes.Length, ct);
            Assert.Equal(shard1Bytes.Length, await store.GetUsedBytesAsync(scope, ct));

            // Exceeding quota throws MeshQuotaExceededException.
            var shard2Bytes = Encoding.UTF8.GetBytes("this-shard-exceeds-remaining-quota");
            var shard2Cid = ShardCid.Compute(shard2Bytes);
            await Assert.ThrowsAsync<MeshQuotaExceededException>(async () =>
                await store.PutShardAsync(scope, shard2Cid, shard2Bytes, quotaBytes: shard1Bytes.Length + 10, ct));

            Assert.Empty(Directory.EnumerateFiles(tempRoot, "*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task FileSystemMeshShardStore_PutManifest_EnforcesMonotonicSequence()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-mesh-manifest-{Guid.NewGuid():N}");
        try
        {
            var store = new FileSystemMeshShardStore(tempRoot);
            const string scope = "owner-alpha";
            const string brainId = "brain-alpha";
            var parsedBrainId = BrainId.Parse(brainId);

            Assert.Null(await store.GetManifestAsync(scope, brainId, ct));

            var shardCid = ShardCid.Compute(Encoding.UTF8.GetBytes("shard-bytes"));
            using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var attackerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            // Initial write with empty SPKI or invalid signature must fail before creating the manifest file.
            var emptySpkiManifest = new EncryptedBrainManifest(brainId, Sequence: 1, [shardCid.Value], 11, FixedCreatedAtUtc, [], [1, 2, 3]);
            await Assert.ThrowsAsync<CryptographicException>(async () =>
                await store.PutManifestAsync(scope, emptySpkiManifest, ct));
            Assert.Null(await store.GetManifestAsync(scope, brainId, ct));

            var m1 = ZeroKnowledgeShardSealer.SignManifest(parsedBrainId, sequence: 1, [shardCid], totalCiphertextBytes: 11, FixedCreatedAtUtc, ownerKey);
            await store.PutManifestAsync(scope, m1, ct);

            var loaded1 = await store.GetManifestAsync(scope, brainId, ct);
            Assert.NotNull(loaded1);
            Assert.Equal(1L, loaded1.Sequence);
            Assert.Equal([shardCid.Value], loaded1.OrderedShardCids);

            // Non-monotonic (equal or lower) sequence must throw MeshManifestSequenceConflictException.
            var conflict = await Assert.ThrowsAsync<MeshManifestSequenceConflictException>(async () =>
                await store.PutManifestAsync(scope, m1, ct));
            Assert.Equal(1L, conflict.ExistingSequence);
            Assert.Equal(1L, conflict.AttemptedSequence);

            var m2 = ZeroKnowledgeShardSealer.SignManifest(parsedBrainId, sequence: 2, [shardCid], totalCiphertextBytes: 22, FixedCreatedAtUtc, ownerKey);
            await store.PutManifestAsync(scope, m2, ct);

            var loaded2 = await store.GetManifestAsync(scope, brainId, ct);
            Assert.NotNull(loaded2);
            Assert.Equal(2L, loaded2.Sequence);
            Assert.Equal(22L, loaded2.TotalCiphertextBytes);

            // Forged higher-sequence manifest copying the victim's SPKI without a valid signature must be rejected.
            var forgedSignature = m2 with { Sequence = 3, TotalCiphertextBytes = 33 };
            await Assert.ThrowsAsync<CryptographicException>(async () =>
                await store.PutManifestAsync(scope, forgedSignature, ct));

            // Validly signed manifest from a different OwnerPublicKeySpki must be rejected even with a higher sequence.
            var forgedOwner = ZeroKnowledgeShardSealer.SignManifest(parsedBrainId, sequence: 3, [shardCid], totalCiphertextBytes: 33, FixedCreatedAtUtc, attackerKey);
            await Assert.ThrowsAsync<CryptographicException>(async () =>
                await store.PutManifestAsync(scope, forgedOwner, ct));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void DeltaEnvelopeAndReplicationReport_ExposeExpectedContractShape()
    {
        var envelope = new DeltaEnvelope(
            Sequence: 10,
            RevocationEpoch: 2,
            StreamKey: "chat/main",
            SealedPayload: [2, 1, 2, 3],
            CreatedAtUtc: FixedCreatedAtUtc,
            LazyCasCids: ["cid-a", "cid-b"]);

        var report = new MeshReplicationReport(
            AppliedCount: 1,
            DuplicateCount: 0,
            RejectedStaleEpochCount: 0,
            LastReplicatedSequence: 10,
            PendingLazyCasCids: ["cid-a", "cid-b"]);

        Assert.Equal(10L, envelope.Sequence);
        Assert.Equal(2L, envelope.RevocationEpoch);
        Assert.Equal(1, report.AppliedCount);
        Assert.Equal(10L, report.LastReplicatedSequence);
        Assert.Equal(["cid-a", "cid-b"], report.PendingLazyCasCids);
    }

    [Fact]
    public async Task MeshHttpEndpoints_PutManifest_Returns403Forbidden_OnOwnerKeyMismatch()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-mesh-http-{Guid.NewGuid():N}");
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        const string brainId = "brain-alpha";
        var parsedBrainId = BrainId.Parse(brainId);

        using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var secondKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ownerSpki = ownerKey.ExportSubjectPublicKeyInfo();
        var secondSpki = secondKey.ExportSubjectPublicKeyInfo();
        using var secondCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(secondKey, "peer-second", now, TimeSpan.FromDays(1));

        var policy = new AllowMultipleKeysTrustPolicy(brainId, ownerSpki, secondSpki);
        var store = new FileSystemMeshShardStore(tempRoot);
        var shardCid = ShardCid.Compute(Encoding.UTF8.GetBytes("shard-bytes"));
        var initialManifest = ZeroKnowledgeShardSealer.SignManifest(parsedBrainId, sequence: 1, [shardCid], totalCiphertextBytes: 11, now, ownerKey);
        await store.PutManifestAsync(brainId, initialManifest, ct);

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<ICapabilityGrantTrustPolicy>(policy);
        builder.Services.AddSingleton<CapabilityGrantVerifier>();
        builder.Services.AddSingleton<IMeshShardStore>(store);

        await using var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Connection.ClientCertificate = secondCert;
            await next(context);
        });
        _ = app.MapBrainMesh(clock: clock);

        try
        {
            await app.StartAsync(ct);
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

            var secondGrant = CapabilityGrantVerifier.MintGrant(
                grantId: "grant-second",
                issuerBrainId: parsedBrainId,
                issuerSigningKey: secondKey,
                subjectPeerId: "peer-second",
                subjectPublicKeySpki: secondSpki,
                allowedScopes: [MeshScopes.ShardReadWrite],
                maxStorageBytes: 1024 * 1024,
                maxRequestsPerMinute: 60,
                issuedAtUtc: now,
                expiresAtUtc: now.AddHours(1),
                revocationEpoch: 0);

            var conflictingOwnerManifest = ZeroKnowledgeShardSealer.SignManifest(parsedBrainId, sequence: 2, [shardCid], totalCiphertextBytes: 22, now, secondKey);

            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var request = new HttpRequestMessage(HttpMethod.Put, $"/mesh/v1/manifests/{brainId}")
            {
                Content = JsonContent.Create(conflictingOwnerManifest, MeshJsonContext.Default.EncryptedBrainManifest),
            };
            request.Headers.Add(MeshHttpEndpoints.GrantHeaderName, MeshHttpEndpoints.EncodeGrantHeader(secondGrant));

            using var response = await client.SendAsync(request, ct);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        finally
        {
            await app.StopAsync(ct);
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private sealed class AllowMultipleKeysTrustPolicy(string brainId, params byte[][] trustedSpkis) : ICapabilityGrantTrustPolicy
    {
        public bool IsTrustedGrantIssuer(string issuerBrainId, ReadOnlyMemory<byte> spki)
            => string.Equals(issuerBrainId, brainId, StringComparison.Ordinal)
                && trustedSpkis.Any(k => CryptographicOperations.FixedTimeEquals(k, spki.Span));

        public long GetMinimumRevocationEpoch(string issuerBrainId) => 0;
    }
}
