using System.Security.Cryptography;
using System.Text;
using IntoChat.Capabilities.Mesh;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace IntoChat.Tests.Unit.Mesh;

public sealed class CapabilityGrantVerifierFacts
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DefaultConstructor_FailsClosedForUntrustedIssuer()
    {
        var clock = new FakeTimeProvider(FixedNow);
        var verifier = new CapabilityGrantVerifier(clock: clock);
        using var issuerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var subjectKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var subjectSpki = subjectKey.ExportSubjectPublicKeyInfo();

        var grant = CapabilityGrantVerifier.MintGrant(
            "grant-1",
            new BrainId("brain-alpha"),
            issuerKey,
            "peer-1",
            subjectSpki,
            [MeshScopes.ShardReadWrite],
            maxStorageBytes: 1024,
            maxRequestsPerMinute: 60,
            issuedAtUtc: FixedNow,
            expiresAtUtc: FixedNow.AddHours(1));

        var decision = verifier.Verify(grant, subjectSpki, MeshScopes.ShardRead);
        Assert.False(decision.Allowed);
        Assert.Equal(CapabilityGrantFailure.UntrustedIssuer, decision.Failure);
    }

    [Fact]
    public void AllowListedPolicy_AcceptsValidGrant_AndRejectsFutureOrInvertedLifetime()
    {
        var clock = new FakeTimeProvider(FixedNow);
        using var issuerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var subjectKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var issuerSpki = issuerKey.ExportSubjectPublicKeyInfo();
        var subjectSpki = subjectKey.ExportSubjectPublicKeyInfo();

        var policy = new AllowListedCapabilityGrantTrustPolicy()
            .AddTrustedIssuer("brain-alpha", issuerSpki);
        var verifier = new CapabilityGrantVerifier(policy, clock);

        var valid = CapabilityGrantVerifier.MintGrant(
            "grant-valid",
            new BrainId("brain-alpha"),
            issuerKey,
            "peer-1",
            subjectSpki,
            [MeshScopes.ShardReadWrite],
            maxStorageBytes: 1024,
            maxRequestsPerMinute: 60,
            issuedAtUtc: FixedNow,
            expiresAtUtc: FixedNow.AddHours(1));
        Assert.True(verifier.Verify(valid, subjectSpki, MeshScopes.ShardRead).Allowed);

        var future = CapabilityGrantVerifier.MintGrant(
            "grant-future",
            new BrainId("brain-alpha"),
            issuerKey,
            "peer-1",
            subjectSpki,
            [MeshScopes.ShardReadWrite],
            maxStorageBytes: 1024,
            maxRequestsPerMinute: 60,
            issuedAtUtc: FixedNow + CapabilityGrantVerifier.MaxClockSkew + TimeSpan.FromSeconds(1),
            expiresAtUtc: FixedNow.AddHours(2));
        var futureDecision = verifier.Verify(future, subjectSpki, MeshScopes.ShardRead);
        Assert.False(futureDecision.Allowed);
        Assert.Equal(CapabilityGrantFailure.NotYetValid, futureDecision.Failure);

        var inverted = valid with { ExpiresAtUtc = valid.IssuedAtUtc };
        var invertedDecision = verifier.Verify(inverted, subjectSpki, MeshScopes.ShardRead);
        Assert.False(invertedDecision.Allowed);
        Assert.Equal(CapabilityGrantFailure.MalformedGrant, invertedDecision.Failure);
    }

    [Fact]
    public async Task FileSystemMeshShardStore_PinsOwnerPublicKeyAndRejectsUnsignedManifest()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-mesh-pin-{Guid.NewGuid():N}");
        try
        {
            var store = new FileSystemMeshShardStore(tempRoot);
            using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var attackerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var cid = ShardCid.Compute(Encoding.UTF8.GetBytes("shard"));

            var unsigned = new EncryptedBrainManifest("brain-pin", 1, [cid.Value], 5, FixedNow, ownerKey.ExportSubjectPublicKeyInfo(), [1, 2, 3]);
            await Assert.ThrowsAsync<CryptographicException>(async () =>
                await store.PutManifestAsync("owner-scope", unsigned, ct));

            var m1 = ZeroKnowledgeShardSealer.SignManifest(new BrainId("brain-pin"), 1, [cid], 5, FixedNow, ownerKey);
            await store.PutManifestAsync("owner-scope", m1, ct);

            var takeover = ZeroKnowledgeShardSealer.SignManifest(new BrainId("brain-pin"), 2, [cid], 5, FixedNow, attackerKey);
            await Assert.ThrowsAsync<CryptographicException>(async () =>
                await store.PutManifestAsync("owner-scope", takeover, ct));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }
}
