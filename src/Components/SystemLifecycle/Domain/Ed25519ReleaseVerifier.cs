using System.Globalization;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace IntoChat.SystemLifecycle.Domain;

public sealed class Ed25519ReleaseVerifier
{
    public const int PublicKeyBytes = 32;
    public const int SignatureBytes = 64;

    private readonly byte[][] _trustedPublicKeys;

    public Ed25519ReleaseVerifier(IEnumerable<byte[]>? trustedPublicKeys = null)
    {
        if (trustedPublicKeys is null)
        {
            _trustedPublicKeys = [];
            return;
        }

        var keys = trustedPublicKeys
            .Select(ValidatePublicKey)
            .ToArray();

        if (keys.Length == 0)
        {
            throw new ArgumentException("At least one pinned Ed25519 release public key is required.");
        }

        _trustedPublicKeys = keys;
    }

    public static (byte[] PrivateKey32, byte[] PublicKey32) GenerateKeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = gen.GenerateKeyPair();
        var priv = ((Ed25519PrivateKeyParameters)pair.Private).GetEncoded();
        var pub = ((Ed25519PublicKeyParameters)pair.Public).GetEncoded();
        return (priv, pub);
    }

    public static byte[] BuildCanonicalSigningBytes(SignedOsReleaseManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var inv = CultureInfo.InvariantCulture;
        var payload = string.Create(
            inv,
            $"intochat-os-release-v1\nversion={manifest.Version}\nepoch={manifest.SecurityEpoch}\narch={manifest.Architecture}\nrootfs_sha256={manifest.RootfsImageSha256.ToLowerInvariant()}\nverity_root={manifest.DmVerityRootHash.ToLowerInvariant()}\nuki_sha256={manifest.SignedUkiSha256.ToLowerInvariant()}\nbytes={manifest.CompressedBytes}\n");
        return Encoding.UTF8.GetBytes(payload);
    }

    public static SignedOsReleaseManifest SignManifest(SignedOsReleaseManifest unsignedManifest, ReadOnlySpan<byte> ed25519PrivateKey32)
    {
        ArgumentNullException.ThrowIfNull(unsignedManifest);
        if (ed25519PrivateKey32.Length != 32)
        {
            throw new ArgumentException("Ed25519 private key seed must be 32 bytes.", nameof(ed25519PrivateKey32));
        }

        var canonical = BuildCanonicalSigningBytes(unsignedManifest);
        var priv = new Ed25519PrivateKeyParameters(ed25519PrivateKey32.ToArray(), 0);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, priv);
        signer.BlockUpdate(canonical, 0, canonical.Length);
        return unsignedManifest with { Ed25519Signature = signer.GenerateSignature() };
    }

    public void VerifyOrThrow(SignedOsReleaseManifest manifest, long minimumAcceptedSecurityEpoch, string expectedArchitecture)
    {
        if (_trustedPublicKeys.Length == 0)
        {
            throw new InvalidOperationException("No pinned Ed25519 release public keys are configured.");
        }

        ValidateManifestFields(manifest, minimumAcceptedSecurityEpoch, expectedArchitecture);
        var canonical = BuildCanonicalSigningBytes(manifest);
        if (!VerifyAgainstPinnedKeys(canonical, manifest.Ed25519Signature!))
        {
            throw new InvalidOperationException("Ed25519 signature verification failed against all pinned IntoChat Release Root keys.");
        }
    }

    private bool VerifyAgainstPinnedKeys(byte[] canonical, byte[] signature)
    {
        foreach (var pubBytes in _trustedPublicKeys)
        {
            var verifier = new Ed25519Signer();
            verifier.Init(forSigning: false, new Ed25519PublicKeyParameters(pubBytes, 0));
            verifier.BlockUpdate(canonical, 0, canonical.Length);
            if (verifier.VerifySignature(signature))
            {
                return true;
            }
        }

        return false;
    }

    private static void ValidateManifestFields(SignedOsReleaseManifest manifest, long minEpoch, string expectedArch)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedArch);
        if (string.IsNullOrWhiteSpace(manifest.Version))
        {
            throw new InvalidOperationException("Release manifest version is empty.");
        }

        if (!string.Equals(manifest.Architecture, expectedArch, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Release manifest architecture '{manifest.Architecture}' does not match host '{expectedArch}'.");
        }

        if (manifest.SecurityEpoch < minEpoch)
        {
            throw new InvalidOperationException($"Anti-rollback violation: release SecurityEpoch {manifest.SecurityEpoch} is older than device minimum epoch {minEpoch}.");
        }

        ValidateHex64(manifest.RootfsImageSha256, nameof(manifest.RootfsImageSha256));
        ValidateHex64(manifest.DmVerityRootHash, nameof(manifest.DmVerityRootHash));
        ValidateHex64(manifest.SignedUkiSha256, nameof(manifest.SignedUkiSha256));
        if (manifest.Ed25519Signature is null || manifest.Ed25519Signature.Length != SignatureBytes)
        {
            throw new InvalidOperationException("Release manifest carries a missing or malformed Ed25519 signature.");
        }
    }

    private static byte[] ValidatePublicKey(byte[]? k)
    {
        if (k is null || k.Length != PublicKeyBytes)
        {
            throw new ArgumentException($"Ed25519 public key must be {PublicKeyBytes} bytes.");
        }

        return (byte[])k.Clone();
    }

    private static void ValidateHex64(string value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 64 || !value.All(Uri.IsHexDigit))
        {
            throw new InvalidOperationException($"Manifest field '{fieldName}' must be a 64-char SHA-256 hex digest.");
        }
    }
}
