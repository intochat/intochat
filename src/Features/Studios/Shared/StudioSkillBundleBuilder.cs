using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace IntoChat.Features.Studios.Shared;

internal static class StudioSkillBundleBuilder
{
    private static readonly Lazy<(byte[] PrivateKey32, byte[] PublicKey32)> ShippedKeyPair = new(static () =>
    {
        var seed = SHA256.HashData("intochat-first-party-skill-ed25519-publisher-v1"u8);
        var priv = new Ed25519PrivateKeyParameters(seed, 0);
        return (priv.GetEncoded(), priv.GeneratePublicKey().GetEncoded());
    });

    public static (byte[] PrivateKey32, byte[] PublicKey32) DerivePublisherKeyPair(string publisherSeed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publisherSeed);
        var seed = SHA256.HashData(Encoding.UTF8.GetBytes($"intochat-skill-publisher-v1:{publisherSeed.Trim()}"));
        var priv = new Ed25519PrivateKeyParameters(seed, 0);
        return (priv.GetEncoded(), priv.GeneratePublicKey().GetEncoded());
    }

    public static SkillBundle FinalizeSignedBundle(
        string skillId, string title, string summary, string icon, string category, string[] requiredEntityContracts,
        ExperienceBehaviorScript[] scripts, ExperienceFeatureFile[] featureFiles,
        double heldOutPassAt1, double baselinePassAt1, double offloadRatio,
        string publisher = "intochat", string[]? screenAppKeys = null, ExperienceOwnerRule[]? ownerRules = null)
    {
        var normalizedScripts = scripts.Select(static s => s with { Sha256 = BehaviorScriptCompilation.ComputeSha256(s.Source) }).ToArray();
        var now = new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);
        var bddCount = featureFiles.Sum(static f => CountGherkinScenarios(f.Content));
        var normalizedOwnerRules = ownerRules is { Length: > 0 } ? ownerRules : null;
        var manifest = BuildShippedManifest(skillId, publisher, title, summary, icon, category,
            requiredEntityContracts, normalizedScripts.Length, featureFiles.Length, now, screenAppKeys, normalizedOwnerRules?.Length ?? 0);
        var cert = new EvalCertificate(string.Empty, 5, heldOutPassAt1, baselinePassAt1, offloadRatio, 0.0, 0, bddCount, bddCount, now, string.Empty, string.Empty);
        var unsigned = new SkillBundle(manifest, [], [], new GiExportedExpertisePack(skillId, now.ToUnixTimeMilliseconds(), [], []),
            normalizedScripts, featureFiles, cert, string.Empty, string.Empty, normalizedOwnerRules);
        var (priv, pub) = ShippedKeyPair.Value;
        return SignBundle(unsigned, priv, pub);
    }

    private static SkillManifest BuildShippedManifest(
        string skillId, string publisher, string title, string summary, string icon, string category,
        string[] requiredEntityContracts, int scriptCount, int featureCount, DateTimeOffset now, string[]? screenAppKeys, int ownerRuleCount)
        => new(skillId, publisher, "1.0.0", title, summary, icon, category, requiredEntityContracts,
            0, 0, 0, scriptCount, featureCount, 0L, string.Empty, now,
            ScreenAppKeys: screenAppKeys is { Length: > 0 } ? screenAppKeys : null, OwnerRuleCount: ownerRuleCount);

    public static SkillBundle SignBundle(SkillBundle unsignedBundle, ReadOnlySpan<byte> privateKey32, ReadOnlySpan<byte> publicKey32)
    {
        ArgumentNullException.ThrowIfNull(unsignedBundle);
        var digest = SkillBundle.ComputeDigest(
            unsignedBundle.Manifest,
            unsignedBundle.CompiledHeads,
            unsignedBundle.WeightBlobs,
            unsignedBundle.Expertise,
            unsignedBundle.Scripts,
            unsignedBundle.FeatureFiles,
            unsignedBundle.OwnerRules);
        var privParams = new Ed25519PrivateKeyParameters(privateKey32.ToArray(), 0);
        var certUnsigned = unsignedBundle.EvalCertificate with { BundleSha256 = digest, SignerPublicKey = Convert.ToHexStringLower(publicKey32) };
        var certSigB64 = Convert.ToBase64String(SignBytes(privParams, BuildCertificatePayload(certUnsigned)));
        var bundleSigB64 = Convert.ToBase64String(SignBytes(privParams, Encoding.UTF8.GetBytes($"intochat-skill-bundle-v1|{digest.ToLowerInvariant()}|{certSigB64}")));
        var provisional = unsignedBundle with
        {
            Manifest = UpdateManifestCounts(unsignedBundle, digest),
            EvalCertificate = certUnsigned with { SignatureBase64 = certSigB64 },
            PublisherSignatureBase64 = bundleSigB64,
            Sha256 = digest,
        };
        var totalBytes = JsonSerializer.SerializeToUtf8Bytes(provisional, MarketplaceContractsJson.Default.SkillBundle).LongLength;
        return totalBytes != provisional.Manifest.TotalSizeBytes ? provisional with { Manifest = provisional.Manifest with { TotalSizeBytes = totalBytes } } : provisional;
    }

    private static SkillManifest UpdateManifestCounts(SkillBundle bundle, string digest)
        => bundle.Manifest with
        {
            CompiledHeadCount = bundle.CompiledHeads.Length,
            ZettelCount = bundle.Expertise?.Zettels?.Length ?? 0,
            RuleCount = bundle.Expertise?.Rules?.Length ?? 0,
            ScriptCount = bundle.Scripts.Length,
            FeatureCount = bundle.FeatureFiles.Length,
            OwnerRuleCount = bundle.OwnerRules?.Length ?? bundle.Manifest.OwnerRuleCount,
            Sha256 = digest,
        };

    public static int CountGherkinScenarios(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) { return 0; }
        var count = 0;
        var inDoc = false;
        foreach (var rawLine in content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith("\"\"\"", StringComparison.Ordinal)) { inDoc = !inDoc; continue; }
            if (inDoc || trimmed.Length == 0 || trimmed.StartsWith('#')) { continue; }
            if (IsScenarioHeading(trimmed)) { count++; }
        }
        return count;
    }

    private static bool IsScenarioHeading(string trimmed)
        => trimmed.StartsWith("Scenario:", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Scenario Outline:", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Scenario Template:", StringComparison.OrdinalIgnoreCase)
           || trimmed.StartsWith("Example:", StringComparison.OrdinalIgnoreCase);

    private static byte[] BuildCertificatePayload(EvalCertificate cert)
    {
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"intochat-skill-cert-v1\nsha256={cert.BundleSha256.ToLowerInvariant()}\nepoch={cert.Epoch}\npass={cert.HeldOutPassAt1:R}\nbase={cert.BaselinePassAt1:R}\noffload={cert.OffloadRatio:R}\nece={cert.ExpectedCalibrationError:R}\nfoils={cert.FoilFalsePositives}\nbdd_pass={cert.BddPassedCount}\nbdd_total={cert.BddTotalCount}\nissued={cert.IssuedAt.UtcTicks}\n");
        return Encoding.UTF8.GetBytes(text);
    }

    private static byte[] SignBytes(Ed25519PrivateKeyParameters privateKey, byte[] payload)
    {
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, privateKey);
        signer.BlockUpdate(payload, 0, payload.Length);
        return signer.GenerateSignature();
    }
}
