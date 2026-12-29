using System.Security.Cryptography;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace IntoChat.Tests.Unit.Mesh;

public sealed class CapabilityGrantVerifierFacts
{
    [Fact]
    public void Constructor_ThrowsArgumentNullException_WhenTrustPolicyIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new CapabilityGrantVerifier(TimeProvider.System, trustPolicy: null!));
    }

    [Fact]
    public void Verify_RejectsUntrustedSelfSignedGrant_WithUntrustedIssuer()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var policy = new InMemoryTrustPolicy();
        var verifier = new CapabilityGrantVerifier(clock, policy);

        using var untrustedKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = untrustedKey.ExportSubjectPublicKeyInfo();
        var grant = CapabilityGrantVerifier.MintGrant(
            grantId: "grant-untrusted",
            issuerBrainId: BrainId.Parse("brain-victim"),
            issuerSigningKey: untrustedKey,
            subjectPeerId: "peer-attacker",
            subjectPublicKeySpki: spki,
            allowedScopes: [MeshScopes.ShardReadWrite],
            maxStorageBytes: 1024 * 1024,
            maxRequestsPerMinute: 60,
            issuedAtUtc: clock.GetUtcNow(),
            expiresAtUtc: clock.GetUtcNow().AddHours(1),
            revocationEpoch: 0);

        var decision = verifier.Verify(grant, spki, MeshScopes.ShardReadWrite);
        Assert.False(decision.Allowed);
        Assert.Equal(CapabilityGrantFailure.UntrustedIssuer, decision.Failure);
    }

    [Fact]
    public void Verify_RejectsMismatchedBrainIdForTrustedKey_WithUntrustedIssuer()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var policy = new InMemoryTrustPolicy();
        var verifier = new CapabilityGrantVerifier(clock, policy);

        using var aliceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var aliceSpki = aliceKey.ExportSubjectPublicKeyInfo();
        policy.Trust("brain-alice", aliceSpki, minimumEpoch: 0);

        var crossTenantGrant = CapabilityGrantVerifier.MintGrant(
            grantId: "grant-cross-tenant",
            issuerBrainId: BrainId.Parse("brain-bob"),
            issuerSigningKey: aliceKey,
            subjectPeerId: "peer-alice",
            subjectPublicKeySpki: aliceSpki,
            allowedScopes: [MeshScopes.ShardReadWrite],
            maxStorageBytes: 1024 * 1024,
            maxRequestsPerMinute: 60,
            issuedAtUtc: clock.GetUtcNow(),
            expiresAtUtc: clock.GetUtcNow().AddHours(1),
            revocationEpoch: 0);

        var decision = verifier.Verify(crossTenantGrant, aliceSpki, MeshScopes.ShardReadWrite);
        Assert.False(decision.Allowed);
        Assert.Equal(CapabilityGrantFailure.UntrustedIssuer, decision.Failure);
    }

    [Fact]
    public void Verify_EnforcesMinimumRevocationEpoch_AndAllowsTrustedCurrentGrant()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var policy = new InMemoryTrustPolicy();
        var verifier = new CapabilityGrantVerifier(clock, policy);

        using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ownerSpki = ownerKey.ExportSubjectPublicKeyInfo();
        policy.Trust("brain-owner", ownerSpki, minimumEpoch: 3);

        var staleGrant = CapabilityGrantVerifier.MintGrant(
            grantId: "grant-stale",
            issuerBrainId: BrainId.Parse("brain-owner"),
            issuerSigningKey: ownerKey,
            subjectPeerId: "peer-owner",
            subjectPublicKeySpki: ownerSpki,
            allowedScopes: [MeshScopes.ShardReadWrite],
            maxStorageBytes: 1024 * 1024,
            maxRequestsPerMinute: 60,
            issuedAtUtc: clock.GetUtcNow(),
            expiresAtUtc: clock.GetUtcNow().AddHours(1),
            revocationEpoch: 2);

        var staleDecision = verifier.Verify(staleGrant, ownerSpki, MeshScopes.ShardReadWrite);
        Assert.False(staleDecision.Allowed);
        Assert.Equal(CapabilityGrantFailure.RevokedEpoch, staleDecision.Failure);

        var freshGrant = CapabilityGrantVerifier.MintGrant(
            grantId: "grant-fresh",
            issuerBrainId: BrainId.Parse("brain-owner"),
            issuerSigningKey: ownerKey,
            subjectPeerId: "peer-owner",
            subjectPublicKeySpki: ownerSpki,
            allowedScopes: [MeshScopes.ShardReadWrite],
            maxStorageBytes: 1024 * 1024,
            maxRequestsPerMinute: 60,
            issuedAtUtc: clock.GetUtcNow(),
            expiresAtUtc: clock.GetUtcNow().AddHours(1),
            revocationEpoch: 3);

        var freshDecision = verifier.Verify(freshGrant, ownerSpki, MeshScopes.ShardReadWrite);
        Assert.True(freshDecision.Allowed);
        Assert.Equal(CapabilityGrantFailure.None, freshDecision.Failure);
    }

    private sealed class InMemoryTrustPolicy : ICapabilityGrantTrustPolicy
    {
        private readonly Dictionary<string, (byte[] Spki, long MinEpoch)> _trusted = new(StringComparer.Ordinal);

        public void Trust(string brainId, byte[] spki, long minimumEpoch)
        {
            _trusted[brainId] = (spki, minimumEpoch);
        }

        public bool IsTrustedGrantIssuer(string issuerBrainId, ReadOnlyMemory<byte> spki)
            => _trusted.TryGetValue(issuerBrainId, out var entry)
                && CryptographicOperations.FixedTimeEquals(entry.Spki, spki.Span);

        public long GetMinimumRevocationEpoch(string issuerBrainId)
            => _trusted.TryGetValue(issuerBrainId, out var entry) ? entry.MinEpoch : long.MaxValue;
    }
}
