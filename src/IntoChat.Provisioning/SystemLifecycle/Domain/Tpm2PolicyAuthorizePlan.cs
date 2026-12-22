using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace IntoChat.SystemLifecycle.Domain;

public sealed record Tpm2Pcr11PolicyDescriptor(
    int PcrIndex,
    string HashAlgorithm,
    string ReleaseVersion,
    long SecurityEpoch,
    string ExpectedPcr11DigestHex,
    string PolicyDigestHex,
    string SignerKeyId,
    byte[] PolicySignature);

public sealed record Tpm2PolicyAuthorizeVerificationResult(
    bool IsValid,
    string? FailureReason,
    string ComputedPolicyDigestHex);

public sealed class Tpm2PolicyAuthorizePlan
{
    public const int UkiPcrIndex = 11;
    public const string DefaultHashAlgorithm = "SHA256";
    public const int Sha256DigestBytes = 32;
    public const int Sha256HexLength = 64;

    private readonly byte[][] _trustedPolicyPublicKeys;

    public Tpm2PolicyAuthorizePlan(IEnumerable<byte[]>? trustedPolicyPublicKeys = null)
    {
        if (trustedPolicyPublicKeys is null)
        {
            _trustedPolicyPublicKeys = [];
            return;
        }

        var keys = trustedPolicyPublicKeys.Select(ValidatePublicKey).ToArray();
        if (keys.Length == 0)
        {
            throw new ArgumentException("At least one pinned TPM2 policy authority public key is required.");
        }

        _trustedPolicyPublicKeys = keys;
    }

    public static string ComputePolicyPcrDigestHex(
        string expectedPcr11DigestHex,
        int pcrIndex = UkiPcrIndex,
        string hashAlgorithm = DefaultHashAlgorithm)
    {
        if (pcrIndex != UkiPcrIndex)
        {
            throw new ArgumentOutOfRangeException(nameof(pcrIndex), $"Only PCR {UkiPcrIndex} is supported for UKI OTA survival.");
        }

        if (!string.Equals(hashAlgorithm, DefaultHashAlgorithm, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Unsupported TPM2 PCR hash algorithm '{hashAlgorithm}'.", nameof(hashAlgorithm));
        }

        var pcrBytes = ParseSha256Hex(expectedPcr11DigestHex, nameof(expectedPcr11DigestHex));
        var prefix = Encoding.UTF8.GetBytes($"TPM2_PolicyPCR\0{pcrIndex}\0{DefaultHashAlgorithm}\0");
        var buffer = new byte[prefix.Length + pcrBytes.Length];
        prefix.CopyTo(buffer, 0);
        pcrBytes.CopyTo(buffer, prefix.Length);
        return Convert.ToHexString(SHA256.HashData(buffer)).ToLowerInvariant();
    }

    public static byte[] BuildCanonicalPolicySigningBytes(Tpm2Pcr11PolicyDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var inv = CultureInfo.InvariantCulture;
        var payload = string.Create(
            inv,
            $"intochat-tpm2-policy-authorize-v1\npcr={descriptor.PcrIndex}\nalg={descriptor.HashAlgorithm.ToUpperInvariant()}\nversion={descriptor.ReleaseVersion}\nepoch={descriptor.SecurityEpoch}\npcr11={descriptor.ExpectedPcr11DigestHex.ToLowerInvariant()}\npolicy_digest={descriptor.PolicyDigestHex.ToLowerInvariant()}\nkey_id={descriptor.SignerKeyId}\n");
        return Encoding.UTF8.GetBytes(payload);
    }

    public static Tpm2Pcr11PolicyDescriptor CreateSignedDescriptor(
        string releaseVersion,
        long securityEpoch,
        string expectedPcr11DigestHex,
        string signerKeyId,
        ReadOnlySpan<byte> ed25519PrivateKey32)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(releaseVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(signerKeyId);
        if (ed25519PrivateKey32.Length != Ed25519ReleaseVerifier.PublicKeyBytes)
        {
            throw new ArgumentException("Ed25519 private key seed must be 32 bytes.", nameof(ed25519PrivateKey32));
        }

        var normalizedPcr11 = Convert.ToHexString(ParseSha256Hex(expectedPcr11DigestHex, nameof(expectedPcr11DigestHex))).ToLowerInvariant();
        var unsignedDescriptor = new Tpm2Pcr11PolicyDescriptor(
            UkiPcrIndex, DefaultHashAlgorithm, releaseVersion.Trim(), securityEpoch,
            normalizedPcr11, ComputePolicyPcrDigestHex(normalizedPcr11), signerKeyId.Trim(), []);

        var canonical = BuildCanonicalPolicySigningBytes(unsignedDescriptor);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, new Ed25519PrivateKeyParameters(ed25519PrivateKey32.ToArray(), 0));
        signer.BlockUpdate(canonical, 0, canonical.Length);
        return unsignedDescriptor with { PolicySignature = signer.GenerateSignature() };
    }

    public Tpm2PolicyAuthorizeVerificationResult VerifyForOtaSurvival(
        Tpm2Pcr11PolicyDescriptor descriptor,
        long minimumSecurityEpoch)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (_trustedPolicyPublicKeys.Length == 0)
        {
            return new Tpm2PolicyAuthorizeVerificationResult(false, "No pinned TPM2 policy authority public keys are configured.", string.Empty);
        }

        var validationError = ValidateDescriptor(descriptor, minimumSecurityEpoch);
        if (validationError is not null)
        {
            return new Tpm2PolicyAuthorizeVerificationResult(false, validationError, string.Empty);
        }

        var computedPolicyDigest = ComputePolicyPcrDigestHex(descriptor.ExpectedPcr11DigestHex, descriptor.PcrIndex, descriptor.HashAlgorithm);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(computedPolicyDigest),
                Encoding.ASCII.GetBytes(descriptor.PolicyDigestHex.ToLowerInvariant())))
        {
            return new Tpm2PolicyAuthorizeVerificationResult(false, "TPM2_PolicyAuthorize policy digest does not match expected PCR 11 measurement.", computedPolicyDigest);
        }

        var canonical = BuildCanonicalPolicySigningBytes(descriptor);
        return VerifyAgainstPinnedKeys(canonical, descriptor.PolicySignature)
            ? new Tpm2PolicyAuthorizeVerificationResult(true, null, computedPolicyDigest)
            : new Tpm2PolicyAuthorizeVerificationResult(false, "TPM2_PolicyAuthorize signature verification failed against all pinned policy authority keys.", computedPolicyDigest);
    }

    private bool VerifyAgainstPinnedKeys(byte[] canonical, byte[] signature)
    {
        foreach (var pubBytes in _trustedPolicyPublicKeys)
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

    private static string? ValidateDescriptor(Tpm2Pcr11PolicyDescriptor descriptor, long minimumSecurityEpoch)
    {
        if (descriptor.PcrIndex != UkiPcrIndex) { return $"Invalid PCR index {descriptor.PcrIndex}; expected PCR {UkiPcrIndex}."; }
        if (!string.Equals(descriptor.HashAlgorithm, DefaultHashAlgorithm, StringComparison.OrdinalIgnoreCase)) { return $"Unsupported hash algorithm '{descriptor.HashAlgorithm}'."; }
        if (string.IsNullOrWhiteSpace(descriptor.ReleaseVersion) || string.IsNullOrWhiteSpace(descriptor.SignerKeyId)) { return "Policy descriptor release version and signer key id must be non-empty."; }
        if (descriptor.SecurityEpoch < minimumSecurityEpoch) { return $"Anti-rollback violation: policy epoch {descriptor.SecurityEpoch} is below minimum {minimumSecurityEpoch}."; }
        if (!IsValidSha256Hex(descriptor.ExpectedPcr11DigestHex) || !IsValidSha256Hex(descriptor.PolicyDigestHex)) { return "Expected PCR 11 digest and policy digest must be 64-character SHA-256 hex strings."; }
        return descriptor.PolicySignature is { Length: Ed25519ReleaseVerifier.SignatureBytes }
            ? null
            : $"Policy signature must be {Ed25519ReleaseVerifier.SignatureBytes} bytes.";
    }

    private static byte[] ParseSha256Hex(string hex, string paramName)
    {
        if (!IsValidSha256Hex(hex))
        {
            throw new ArgumentException("Value must be a 64-character SHA-256 hex string.", paramName);
        }

        return Convert.FromHexString(hex);
    }

    private static bool IsValidSha256Hex(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length == Sha256HexLength
           && value.All(Uri.IsHexDigit);

    private static byte[] ValidatePublicKey(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != Ed25519ReleaseVerifier.PublicKeyBytes)
        {
            throw new ArgumentException($"Ed25519 public key must be {Ed25519ReleaseVerifier.PublicKeyBytes} bytes.", nameof(key));
        }

        return [.. key];
    }
}
