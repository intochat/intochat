using System.Runtime.CompilerServices;
using IntoChat.Sdk.Sandbox.Marketplace;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Marketplace;

internal static class SkillBundleSigning
{
    public const int PublicKeyBytes = 32;
    public const int PrivateKeyBytes = 32;
    public const int SignatureBytes = 64;

    public static (byte[] PrivateKey32, byte[] PublicKey32) GenerateRandomKeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = gen.GenerateKeyPair();
        return (((Ed25519PrivateKeyParameters)pair.Private).GetEncoded(), ((Ed25519PublicKeyParameters)pair.Public).GetEncoded());
    }

    public static byte[] BuildCertificatePayload(EvalCertificate cert)
    {
        ArgumentNullException.ThrowIfNull(cert);
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"intochat-skill-cert-v1\nsha256={cert.BundleSha256.ToLowerInvariant()}\nepoch={cert.Epoch}\npass={cert.HeldOutPassAt1:R}\nbase={cert.BaselinePassAt1:R}\noffload={cert.OffloadRatio:R}\nece={cert.ExpectedCalibrationError:R}\nfoils={cert.FoilFalsePositives}\nbdd_pass={cert.BddPassedCount}\nbdd_total={cert.BddTotalCount}\nissued={cert.IssuedAt.UtcTicks}\n");
        return Encoding.UTF8.GetBytes(text);
    }

    public static byte[] BuildBundlePayload(string bundleSha256, string certSignatureBase64)
        => Encoding.UTF8.GetBytes($"intochat-skill-bundle-v1|{bundleSha256.ToLowerInvariant()}|{certSignatureBase64}");

    public static SoftwareSkillPackage SignBundle(SoftwareSkillPackage unsignedBundle, ReadOnlySpan<byte> privateKey32, ReadOnlySpan<byte> publicKey32)
    {
        ArgumentNullException.ThrowIfNull(unsignedBundle);
        if (privateKey32.Length != PrivateKeyBytes) { throw new ArgumentException($"Ed25519 private key must be {PrivateKeyBytes} bytes.", nameof(privateKey32)); }
        if (publicKey32.Length != PublicKeyBytes) { throw new ArgumentException($"Ed25519 public key must be {PublicKeyBytes} bytes.", nameof(publicKey32)); }
        var digest = SoftwareSkillPackage.ComputeDigest(unsignedBundle.Manifest, unsignedBundle.CompiledHeads, unsignedBundle.WeightBlobs,
            unsignedBundle.Expertise, unsignedBundle.Scripts, unsignedBundle.FeatureFiles, unsignedBundle.OwnerRules);
        var privParams = new Ed25519PrivateKeyParameters(privateKey32.ToArray(), 0);
        var certUnsigned = unsignedBundle.EvalCertificate with { BundleSha256 = digest, SignerPublicKey = Convert.ToHexStringLower(publicKey32) };
        var certSigB64 = Convert.ToBase64String(SignBytes(privParams, BuildCertificatePayload(certUnsigned)));
        var bundleSigB64 = Convert.ToBase64String(SignBytes(privParams, BuildBundlePayload(digest, certSigB64)));
        var provisional = unsignedBundle with
        {
            Manifest = FinalizeManifest(unsignedBundle, digest),
            EvalCertificate = certUnsigned with { SignatureBase64 = certSigB64 },
            PublisherSignatureBase64 = bundleSigB64,
            Sha256 = digest,
        };
        var totalBytes = JsonSerializer.SerializeToUtf8Bytes(provisional, MarketplaceContractsJson.Default.SoftwareSkillPackage).LongLength;
        return totalBytes != provisional.Manifest.TotalSizeBytes ? provisional with { Manifest = provisional.Manifest with { TotalSizeBytes = totalBytes } } : provisional;
    }

    public static bool VerifyBundleSignature(SoftwareSkillPackage bundle, ISkillSignerTrustStore trustStore, out string? error)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (trustStore is null)
        {
            error = "Skill signer trust store is required to verify bundle signatures.";
            return false;
        }

        if (!TryValidateDigestAndCertHeader(bundle, out error)) { return false; }
        var cert = bundle.EvalCertificate!;
        if (!TryDecodeKeys(cert, bundle.PublisherSignatureBase64, out var pubBytes, out var certSigBytes, out var bundleSigBytes, out error))
        {
            return false;
        }

        if (!trustStore.IsTrustedSigner(bundle.Manifest.Publisher, pubBytes, out var trustError))
        {
            error = trustError ?? $"Untrusted Ed25519 signer public key for publisher '{bundle.Manifest.Publisher}'.";
            return false;
        }

        var pubParams = new Ed25519PublicKeyParameters(pubBytes, 0);
        if (!VerifyBytes(pubParams, BuildCertificatePayload(cert), certSigBytes))
        {
            error = "EvalCertificate Ed25519 signature verification failed.";
            return false;
        }
        if (!VerifyBytes(pubParams, BuildBundlePayload(bundle.Sha256, cert.SignatureBase64 ?? string.Empty), bundleSigBytes))
        {
            error = "SkillBundle PublisherSignatureBase64 Ed25519 verification failed.";
            return false;
        }
        return true;
    }

    private static SoftwareSkillManifest FinalizeManifest(SoftwareSkillPackage b, string digest) => b.Manifest with
    {
        CompiledHeadCount = b.CompiledHeads.Length,
        ZettelCount = b.Expertise?.Zettels?.Length ?? 0,
        RuleCount = b.Expertise?.Rules?.Length ?? 0,
        ScriptCount = b.Scripts.Length,
        FeatureCount = b.FeatureFiles.Length,
        OwnerRuleCount = b.OwnerRules?.Length ?? b.Manifest.OwnerRuleCount,
        Sha256 = digest,
    };

    private static bool TryValidateDigestAndCertHeader(SoftwareSkillPackage bundle, out string? error)
    {
        if (bundle.Manifest is null || string.IsNullOrWhiteSpace(bundle.Manifest.Publisher))
        {
            error = "SkillBundle manifest publisher is missing.";
            return false;
        }
        var manifestPublisher = InMemorySkillSignerTrustStore.NormalizePublisher(bundle.Manifest.Publisher);
        if (!string.IsNullOrWhiteSpace(bundle.Manifest.SkillId))
        {
            var slash = bundle.Manifest.SkillId.IndexOf('/', StringComparison.Ordinal);
            if (slash > 0)
            {
                var skillIdPublisher = InMemorySkillSignerTrustStore.NormalizePublisher(bundle.Manifest.SkillId[..slash]);
                if (!string.Equals(skillIdPublisher, manifestPublisher, StringComparison.Ordinal))
                {
                    error = $"SkillBundle manifest publisher '{manifestPublisher}' does not match SkillId publisher prefix '{skillIdPublisher}'.";
                    return false;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(bundle.Sha256) || string.IsNullOrWhiteSpace(bundle.Manifest.Sha256)
            || !string.Equals(bundle.Sha256, bundle.Manifest.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            error = "SkillBundle manifest SHA-256 does not match bundle SHA-256.";
            return false;
        }
        var expectedDigest = SoftwareSkillPackage.ComputeDigest(bundle.Manifest, bundle.CompiledHeads, bundle.WeightBlobs,
            bundle.Expertise, bundle.Scripts, bundle.FeatureFiles, bundle.OwnerRules);
        if (!string.Equals(expectedDigest, bundle.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            error = $"SkillBundle content digest mismatch: expected '{expectedDigest}', got '{bundle.Sha256}'.";
            return false;
        }
        var cert = bundle.EvalCertificate;
        if (cert is null || !string.Equals(cert.BundleSha256, bundle.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            error = "EvalCertificate BundleSha256 does not match SkillBundle SHA-256.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(cert.SignerPublicKey) || cert.SignerPublicKey.Length != PublicKeyBytes * 2 || !cert.SignerPublicKey.All(Uri.IsHexDigit))
        {
            error = "EvalCertificate SignerPublicKey must be a 64-char Ed25519 hex key.";
            return false;
        }
        error = null;
        return true;
    }

    private static bool TryDecodeKeys(
        EvalCertificate cert, string? bundleSignatureBase64,
        out byte[] pubBytes, out byte[] certSigBytes, out byte[] bundleSigBytes, out string? error)
    {
        pubBytes = [];
        certSigBytes = [];
        bundleSigBytes = [];
        try
        {
            pubBytes = Convert.FromHexString(cert.SignerPublicKey!);
            certSigBytes = Convert.FromBase64String(cert.SignatureBase64 ?? string.Empty);
            bundleSigBytes = Convert.FromBase64String(bundleSignatureBase64 ?? string.Empty);
        }
        catch (FormatException ex)
        {
            error = $"Malformed Ed25519 key or signature encoding: {ex.Message}";
            return false;
        }
        if (certSigBytes.Length != SignatureBytes || bundleSigBytes.Length != SignatureBytes)
        {
            error = "Missing or malformed 64-byte Ed25519 signature.";
            return false;
        }
        error = null;
        return true;
    }

    private static byte[] SignBytes(Ed25519PrivateKeyParameters privateKey, byte[] payload)
    {
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, privateKey);
        signer.BlockUpdate(payload, 0, payload.Length);
        return signer.GenerateSignature();
    }

    private static bool VerifyBytes(Ed25519PublicKeyParameters publicKey, byte[] payload, byte[] signature)
    {
        var verifier = new Ed25519Signer();
        verifier.Init(forSigning: false, publicKey);
        verifier.BlockUpdate(payload, 0, payload.Length);
        return verifier.VerifySignature(signature);
    }
}
