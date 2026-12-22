using IntoChat.OS.Contracts.Platform;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace IntoChat.SystemLifecycle.Domain;

public sealed class Ed25519ReleaseVerifier
{
    public const int PublicKeyBytes = 32;
    public const int SignatureBytes = 64;

    public static readonly byte[] DefaultPinnedReleasePublicKey = Convert.FromHexString("3D4017C3E843895A92B70AA74D1B7EBC9C982CCF2EC4968CC0CD55F12AF4660C");

    private readonly byte[][] _trustedPublicKeys;

    public Ed25519ReleaseVerifier(IEnumerable<byte[]>? trustedPublicKeys = null)
    {
        if (trustedPublicKeys is null)
        {
            _trustedPublicKeys = [DefaultPinnedReleasePublicKey];
            return;
        }

        var keys = trustedPublicKeys.Select(ValidatePublicKey).ToArray();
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
        return CanonicalReleaseSigningPayload.BuildOsReleaseV1Bytes(
            manifest.Version,
            manifest.SecurityEpoch,
            manifest.Architecture,
            manifest.RootfsImageSha256,
            manifest.DmVerityRootHash,
            manifest.SignedUkiSha256,
            manifest.CompressedBytes);
    }

    public static SignedOsReleaseManifest SignManifest(SignedOsReleaseManifest unsignedManifest, ReadOnlySpan<byte> ed25519PrivateKey32)
    {
        ArgumentNullException.ThrowIfNull(unsignedManifest);
        if (ed25519PrivateKey32.Length != PublicKeyBytes)
        {
            throw new ArgumentException("Ed25519 private key seed must be 32 bytes.", nameof(ed25519PrivateKey32));
        }

        var canonical = BuildCanonicalSigningBytes(unsignedManifest);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, new Ed25519PrivateKeyParameters(ed25519PrivateKey32.ToArray(), 0));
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
        if (!VerifyAgainstPinnedKeys(canonical, manifest.Ed25519Signature))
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

        PlatformLifecycleRules.Enforce(
            "VerifyReleaseManifest",
            PlatformLifecycleRules.ArchitectureMatchesHost(expectedArch, manifest.Architecture),
            PlatformLifecycleRules.SecurityEpochMonotonic(minEpoch, manifest.SecurityEpoch),
            PlatformLifecycleRules.ValidDigestHex64(manifest.RootfsImageSha256, nameof(manifest.RootfsImageSha256)),
            PlatformLifecycleRules.ValidDigestHex64(manifest.DmVerityRootHash, nameof(manifest.DmVerityRootHash)),
            PlatformLifecycleRules.ValidDigestHex64(manifest.SignedUkiSha256, nameof(manifest.SignedUkiSha256)));

        if (manifest.Ed25519Signature is not { Length: SignatureBytes })
        {
            throw new InvalidOperationException("Release manifest carries a missing or malformed Ed25519 signature.");
        }
    }

    private static byte[] ValidatePublicKey(byte[]? k)
    {
        if (k is not { Length: PublicKeyBytes })
        {
            throw new ArgumentException($"Ed25519 public key must be {PublicKeyBytes} bytes.");
        }

        return (byte[])k.Clone();
    }
}
