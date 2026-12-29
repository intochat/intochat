using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Software.Marketplace.Runtime.Shell.Skills;
using IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace IntoChat.Software.Marketplace.Specs;

public sealed class SkillBundleSigningTrustFacts
{
    private static readonly DateTimeOffset FixedIssuedAt = new(2026, 12, 28, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ThrowawaySelfSignedBundle_IsRejectedByVerifyBundleSignatureAndHttpValidatorAndScanner()
    {
        var (attackerPriv, attackerPub) = SkillBundleSigning.GenerateRandomKeyPair();
        var bundle = CreateSignedCanaryBundle("untrusted-attacker", "canary-self-signed-skill", attackerPriv, attackerPub);

        var (otherPriv, otherPub) = SkillBundleSigning.GenerateRandomKeyPair();
        _ = otherPriv;
        var configuredStore = InMemorySkillSignerTrustStore.ForSinglePublisherKey("intochat", otherPub);

        Assert.False(SkillBundleSigning.VerifyBundleSignature(bundle, InMemorySkillSignerTrustStore.Empty, out var emptyError));
        Assert.Contains("Untrusted", emptyError, StringComparison.OrdinalIgnoreCase);

        Assert.False(SkillBundleSigning.VerifyBundleSignature(bundle, configuredStore, out var configuredError));
        Assert.Contains("Untrusted", configuredError, StringComparison.OrdinalIgnoreCase);

        var payload = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SoftwareSkillPackage);
        var (httpBundleDefault, _, httpErrorDefault) = SkillBundleHttpValidator.DeserializeAndVerify(payload);
        Assert.Null(httpBundleDefault);
        Assert.NotNull(httpErrorDefault);

        var (httpBundleConfigured, _, httpErrorConfigured) = SkillBundleHttpValidator.DeserializeAndVerify(payload, configuredStore);
        Assert.Null(httpBundleConfigured);
        Assert.NotNull(httpErrorConfigured);

        var scanStrict = BundlePrivacyAndSafetyScanner.Scan(bundle, compiledPeBlobs: null, requireSigned: true, requireFeatureFiles: true, trustStore: configuredStore);
        Assert.False(scanStrict.Passed);
        Assert.Contains(scanStrict.Findings, f => f.Contains("Untrusted", StringComparison.OrdinalIgnoreCase));

        var scanSignedWithOptionalFlag = BundlePrivacyAndSafetyScanner.Scan(bundle, compiledPeBlobs: null, requireSigned: false, requireFeatureFiles: false, trustStore: configuredStore);
        Assert.False(scanSignedWithOptionalFlag.Passed);
        Assert.Contains(scanSignedWithOptionalFlag.Findings, f => f.Contains("Untrusted", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ThrowawaySelfSignedBundle_IsRejectedByMarketplaceCatalogAndCliVerification()
    {
        var (attackerPriv, attackerPub) = SkillBundleSigning.GenerateRandomKeyPair();
        var bundle = CreateSignedCanaryBundle("untrusted-attacker", "canary-self-signed-skill", attackerPriv, attackerPub);

        var state = new InMemoryPersistentState<MarketplaceState>();
        var catalog = new MarketplaceCatalog(state, callerAmbient: OrleansCallerAmbient.Instance, trustStore: InMemorySkillSignerTrustStore.Empty);
        using (OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("untrusted-attacker"), "untrusted-attacker")))
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.UpsertSkill(bundle));
            Assert.Contains("Untrusted", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"intochat-untrusted-{Guid.NewGuid():N}.intochatskill");
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(bundle, MarketplaceContractsJson.Default.SoftwareSkillPackage);
            await File.WriteAllBytesAsync(tempFile, bytes, TestContext.Current.CancellationToken);

            var (ok, _, _, findings) = await SkillCliVerification.VerifyBundleFileAsync(tempFile, allowUnsigned: false, TestContext.Current.CancellationToken);
            Assert.False(ok);
            Assert.Contains(findings, f => f.Contains("Untrusted", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (File.Exists(tempFile)) { File.Delete(tempFile); }
        }
    }

    [Fact]
    public void TrustedPublisherKey_VerifiesMatchingPublisher_AndRejectsPublisherSpoofing()
    {
        var (alicePriv, alicePub) = SkillBundleSigning.GenerateRandomKeyPair();
        var trustStore = InMemorySkillSignerTrustStore.ForSinglePublisherKey("alice", alicePub);

        var validBundle = CreateSignedCanaryBundle("alice", "legit-skill", alicePriv, alicePub);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(validBundle, trustStore, out var validError), validError);

        var payload = JsonSerializer.SerializeToUtf8Bytes(validBundle, MarketplaceContractsJson.Default.SoftwareSkillPackage);
        var (httpBundle, expectedDigest, httpError) = SkillBundleHttpValidator.DeserializeAndVerify(payload, trustStore);
        Assert.NotNull(httpBundle);
        Assert.Equal(validBundle.Sha256, expectedDigest);
        Assert.Null(httpError);

        // Alice's key must NOT be allowed to sign a bundle claiming Publisher = "intochat".
        var spoofedPublisherBundle = CreateSignedCanaryBundle("intochat", "spoofed-skill", alicePriv, alicePub);
        Assert.False(SkillBundleSigning.VerifyBundleSignature(spoofedPublisherBundle, trustStore, out var spoofError));
        Assert.Contains("Untrusted", spoofError, StringComparison.OrdinalIgnoreCase);

        // Alice's key must NOT be allowed to sign a bundle with mismatched SkillId prefix ("intochat/...") vs Manifest.Publisher ("alice").
        var mismatchedPrefixBundle = CreateSignedCanaryBundle("alice", "spoofed-prefix", alicePriv, alicePub, skillIdOverride: "intochat/spoofed-prefix");
        Assert.False(SkillBundleSigning.VerifyBundleSignature(mismatchedPrefixBundle, trustStore, out var prefixError));
        Assert.Contains("does not match SkillId publisher prefix", prefixError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TrustStore_SupportsKeyRotation_AndFailsClosedOnRevocation()
    {
        var (oldPriv, oldPub) = SkillBundleSigning.GenerateRandomKeyPair();
        var (newPriv, newPub) = SkillBundleSigning.GenerateRandomKeyPair();
        var trustStore = new InMemorySkillSignerTrustStore();
        trustStore.TrustPublisherKey("intochat", oldPub);
        trustStore.TrustPublisherKey("intochat", newPub);

        var bundleOld = CreateSignedCanaryBundle("intochat", "rotation-old", oldPriv, oldPub);
        var bundleNew = CreateSignedCanaryBundle("intochat", "rotation-new", newPriv, newPub);

        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundleOld, trustStore, out var err1), err1);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundleNew, trustStore, out var err2), err2);

        trustStore.RevokeKey(oldPub);

        Assert.False(SkillBundleSigning.VerifyBundleSignature(bundleOld, trustStore, out var revokedErr));
        Assert.Contains("revoked", revokedErr, StringComparison.OrdinalIgnoreCase);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(bundleNew, trustStore, out var err3), err3);
    }

    [Fact]
    public void TrustStore_SupportsPinnedEvalAuthorityKeys_AndConfigurationBinding()
    {
        var (authorityPriv, authorityPub) = SkillBundleSigning.GenerateRandomKeyPair();
        var (revokedPriv, revokedPub) = SkillBundleSigning.GenerateRandomKeyPair();

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TrustedSkillSigners:Publishers:alice:0"] = Convert.ToHexStringLower(revokedPub),
                ["TrustedSkillSigners:EvalAuthorities:0"] = Convert.ToHexStringLower(authorityPub),
                ["TrustedSkillSigners:RevokedKeys:0"] = Convert.ToHexStringLower(revokedPub),
            })
            .Build();

        var trustStore = InMemorySkillSignerTrustStore.FromConfiguration(config.GetSection("TrustedSkillSigners"));

        var evalSignedBundle = CreateSignedCanaryBundle("community-publisher", "eval-certified-skill", authorityPriv, authorityPub);
        Assert.True(SkillBundleSigning.VerifyBundleSignature(evalSignedBundle, trustStore, out var evalErr), evalErr);

        var revokedBundle = CreateSignedCanaryBundle("alice", "revoked-skill", revokedPriv, revokedPub);
        Assert.False(SkillBundleSigning.VerifyBundleSignature(revokedBundle, trustStore, out var revokedErr));
        Assert.Contains("revoked", revokedErr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SignShippedBundle_DoesNotUseHardcodedDeterministicPrivateKey()
    {
        var unsigned = CreateUnsignedCanaryBundle("intochat", "shipped-check");
        var first = SkillSigningAndWeightCodec.SignShippedBundle(unsigned);
        var second = SkillSigningAndWeightCodec.SignShippedBundle(unsigned);

        Assert.NotEqual(first.EvalCertificate.SignerPublicKey, second.EvalCertificate.SignerPublicKey);
    }

    private static SoftwareSkillPackage CreateSignedCanaryBundle(
        string publisher,
        string slug,
        byte[] privateKey32,
        byte[] publicKey32,
        string? skillIdOverride = null)
        => SkillBundleSigning.SignBundle(CreateUnsignedCanaryBundle(publisher, slug, skillIdOverride), privateKey32, publicKey32);

    private static SoftwareSkillPackage CreateUnsignedCanaryBundle(
        string publisher,
        string slug,
        string? skillIdOverride = null)
    {
        var skillId = skillIdOverride ?? $"{publisher}/{slug}";
        var manifest = new SoftwareSkillManifest(
            SkillId: skillId,
            Publisher: publisher,
            Version: "1.0.0",
            Title: "Canary Skill",
            Summary: "Inert canary skill bundle for signature trust verification tests.",
            Icon: "sparkles",
            Category: "Skill",
            RequiredEntityContracts: [],
            CompiledHeadCount: 0,
            ZettelCount: 0,
            RuleCount: 0,
            ScriptCount: 0,
            FeatureCount: 1,
            TotalSizeBytes: 0L,
            Sha256: string.Empty,
            PublishedAt: FixedIssuedAt);

        var feature = new SoftwareFeatureFile(
            Path: $"features/{slug}.feature",
            Content: $"Feature: {slug}\n  Scenario: Canary verification\n    Given an inert canary bundle\n    When verified\n    Then signature trust is enforced\n");

        var cert = new EvalCertificate(
            BundleSha256: string.Empty,
            Epoch: 1,
            HeldOutPassAt1: 1.0,
            BaselinePassAt1: 0.5,
            OffloadRatio: 0.9,
            ExpectedCalibrationError: 0.0,
            FoilFalsePositives: 0,
            BddPassedCount: 1,
            BddTotalCount: 1,
            IssuedAt: FixedIssuedAt,
            SignerPublicKey: string.Empty,
            SignatureBase64: string.Empty);

        return new SoftwareSkillPackage(
            Manifest: manifest,
            CompiledHeads: [],
            WeightBlobs: [],
            Expertise: null,
            Scripts: [],
            FeatureFiles: [feature],
            EvalCertificate: cert,
            PublisherSignatureBase64: string.Empty,
            Sha256: string.Empty);
    }
}
