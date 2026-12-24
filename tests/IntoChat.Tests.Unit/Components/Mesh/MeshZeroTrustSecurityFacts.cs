using System.Security.Cryptography;
using System.Text;
using IntoChat.Capabilities.Http;
using IntoChat.Capabilities.Mesh;
using IntoChat.Mesh;
using IntoChat.Kernel;

namespace IntoChat.Tests.Unit.Components.Mesh;

public sealed class MeshZeroTrustSecurityFacts
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("")]
    [InlineData("../etc/passwd")]
    [InlineData("0123456789abcdef")]
    [InlineData("0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeg")]
    public void ShardCidRejectsMalformedOrPathTraversalStrings(string bad)
    {
        Assert.False(ShardCid.TryParse(bad, out _));
        Assert.Throws<ArgumentException>(() => ShardCid.Parse(bad));
    }

    [Fact]
    public void ZeroKnowledgeShardSealerEncryptsBindsContextAndVerifiesManifestSignature()
    {
        var masterKey = RandomNumberGenerator.GetBytes(32);
        var brainA = new BrainId("brain-alice");
        var brainB = new BrainId("brain-bob");
        var secretPayload = Encoding.UTF8.GetBytes("super-secret-journal-entry-that-friend-pc-must-never-read");

        var (cid, ciphertext) = ZeroKnowledgeShardSealer.SealShard(masterKey, brainA, shardIndex: 0, secretPayload);
        Assert.Equal(ShardCid.Compute(ciphertext), cid);
        Assert.False(Encoding.UTF8.GetString(ciphertext).Contains("super-secret", StringComparison.Ordinal));

        // Round-trip open succeeds with matching master key, brainId, and shardIndex.
        var opened = ZeroKnowledgeShardSealer.OpenShard(masterKey, brainA, shardIndex: 0, cid, ciphertext);
        Assert.Equal(secretPayload, opened);

        // Wrong shardIndex or wrong brainId fails AEAD authentication.
        Assert.ThrowsAny<CryptographicException>(() =>
            ZeroKnowledgeShardSealer.OpenShard(masterKey, brainA, shardIndex: 1, cid, ciphertext));
        Assert.ThrowsAny<CryptographicException>(() =>
            ZeroKnowledgeShardSealer.OpenShard(masterKey, brainB, shardIndex: 0, cid, ciphertext));

        // Tampered ciphertext fails CID verification before decryption.
        var tampered = (byte[])ciphertext.Clone();
        tampered[^1] ^= 0xFF;
        Assert.Throws<CryptographicException>(() =>
            ZeroKnowledgeShardSealer.OpenShard(masterKey, brainA, shardIndex: 0, cid, tampered));

        // Manifest signing and verification with NIST P-256 ECDSA.
        using var ownerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var manifest = ZeroKnowledgeShardSealer.SignManifest(brainA, sequence: 1, [cid], ciphertext.Length, FixedNow, ownerKey);
        Assert.True(ZeroKnowledgeShardSealer.VerifyManifest(manifest, ownerKey.ExportSubjectPublicKeyInfo()));

        var forgedManifest = manifest with { Sequence = 2 };
        Assert.False(ZeroKnowledgeShardSealer.VerifyManifest(forgedManifest, ownerKey.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void CapabilityGrantVerifierEnforcesMtlsBindingScopesQuotaRateLimitAndRevocationEpoch()
    {
        using var aliceKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var bobKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var eveKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var aliceSpki = aliceKey.ExportSubjectPublicKeyInfo();
        var bobSpki = bobKey.ExportSubjectPublicKeyInfo();
        var eveSpki = eveKey.ExportSubjectPublicKeyInfo();

        long currentEpoch = 1;
        var currentTime = FixedNow;
        var clock = new ManualClock(currentTime);

        var verifier = new CapabilityGrantVerifier(
            clock,
            issuerTrustPredicate: (_, spki) => CryptographicOperations.FixedTimeEquals(spki.Span, aliceSpki),
            minimumRevocationEpochLookup: _ => currentEpoch);

        var grant = CapabilityGrantVerifier.MintGrant(
            grantId: "g-1",
            issuerBrainId: new BrainId("brain-alice"),
            issuerSigningKey: aliceKey,
            subjectPeerId: "peer-bob",
            subjectPublicKeySpki: bobSpki,
            allowedScopes: [MeshScopes.ShardReadWrite],
            maxStorageBytes: 4096,
            maxRequestsPerMinute: 2,
            issuedAtUtc: FixedNow,
            expiresAtUtc: FixedNow.AddHours(1),
            revocationEpoch: 1);

        // 1. Stolen bearer token presented over Eve's mTLS certificate is rejected!
        var stolenAttempt = verifier.Verify(grant, eveSpki, MeshScopes.ShardReadWrite, consumeRateBudget: false);
        Assert.Equal(CapabilityGrantFailure.PeerCertificateMismatch, stolenAttempt.Failure);

        // 2. Scope escalation (envelope.relay on a shard.rw grant) is rejected!
        var relayAttempt = verifier.Verify(grant, bobSpki, MeshScopes.EnvelopeRelay, consumeRateBudget: false);
        Assert.Equal(CapabilityGrantFailure.ScopeDenied, relayAttempt.Failure);

        // 3. Quota overrun is rejected!
        var quotaAttempt = verifier.Verify(grant, bobSpki, MeshScopes.ShardReadWrite, projectedStorageBytes: 8192, consumeRateBudget: false);
        Assert.Equal(CapabilityGrantFailure.StorageQuotaExceeded, quotaAttempt.Failure);

        // 4. First 2 requests in the minute window pass (including implied mesh.shard.read); 3rd is rate-limited!
        Assert.True(verifier.Verify(grant, bobSpki, MeshScopes.ShardReadWrite, projectedStorageBytes: 1024).Allowed);
        Assert.True(verifier.Verify(grant, aliceSpki, MeshScopes.ShardRead).Allowed);
        Assert.Equal(CapabilityGrantFailure.RateLimited, verifier.Verify(grant, bobSpki, MeshScopes.ShardRead).Failure);

        // 5. Advancing clock to next minute resets rate window, then bumping revocation epoch immediately revokes!
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(verifier.Verify(grant, bobSpki, MeshScopes.ShardRead).Allowed);

        currentEpoch = 2;
        Assert.Equal(CapabilityGrantFailure.RevokedEpoch, verifier.Verify(grant, bobSpki, MeshScopes.ShardRead, consumeRateBudget: false).Failure);

        // 6. Expiry rejects expired grants.
        currentEpoch = 1;
        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(CapabilityGrantFailure.Expired, verifier.Verify(grant, bobSpki, MeshScopes.ShardRead, consumeRateBudget: false).Failure);
    }

    [Fact]
    public void PinnedPeerCertificateValidatorAcceptsOnlyPinnedNistP256Certificates()
    {
        using var friendKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var strangerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        using var friendCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(friendKey, "friend-pc", FixedNow, TimeSpan.FromDays(7));
        using var strangerCert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(strangerKey, "stranger-pc", FixedNow, TimeSpan.FromDays(7));

        var clock = new ManualClock(FixedNow);
        var validator = PinnedPeerCertificateValidator.FromPinnedSpkis([friendKey.ExportSubjectPublicKeyInfo()], clock);

        Assert.True(validator.Validate(friendCert));
        Assert.False(validator.Validate(strangerCert));
        Assert.False(validator.Validate(null));

        clock.Advance(TimeSpan.FromDays(10));
        Assert.False(validator.Validate(friendCert));
    }

    [Fact]
    public void EgressMeshPeerHandlerAllowsLoopbackSocks5AndRejectsNonLoopbackProxies()
    {
        using var peerKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var cert = PinnedPeerCertificateTools.CreateSelfSignedPeerCertificate(peerKey, "alice", DateTimeOffset.UtcNow, TimeSpan.FromHours(1));

        using var validHandler = Egress.MeshPeerHandler(new MeshPeerOptions(
            cert,
            _ => true,
            new Uri("socks5://127.0.0.1:1055")));
        Assert.True(validHandler.UseProxy);
        Assert.False(validHandler.AllowAutoRedirect);

        Assert.Throws<ArgumentException>(() => Egress.MeshPeerHandler(new MeshPeerOptions(
            cert,
            _ => true,
            new Uri("socks5://10.0.0.5:1055"))));

        Assert.Throws<ArgumentException>(() => Egress.MeshPeerHandler(new MeshPeerOptions(
            cert,
            _ => true,
            new Uri("http://127.0.0.1:1055"))));
    }

    [Fact]
    public void KernelDiscoversMeshSoftwareInComponentCatalog()
    {
        var mesh = Assert.Single(RuntimeModules.All, m => m.RuntimeId.ToString() == "mesh");
        Assert.Equal(typeof(MeshSoftware), mesh.SoftwareType);
        Assert.Contains(typeof(MeshSoftware).Assembly, RuntimeModules.ComponentAssemblies);
    }

    private sealed class ManualClock(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}
