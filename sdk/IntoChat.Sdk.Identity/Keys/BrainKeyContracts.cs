using System.Security.Cryptography;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Sdk.Identity.Keys;

public sealed record BrainPublicKeys(byte[] SigningKey, byte[] ExchangeKey)
{
    public bool Matches(BrainPublicKeys? other)
        => other is not null
            && SigningKey.AsSpan().SequenceEqual(other.SigningKey)
            && ExchangeKey.AsSpan().SequenceEqual(other.ExchangeKey);
}

public sealed record BrainKeyRotationProof(
    BrainId BrainId,
    BrainPublicKeys PreviousKeys,
    BrainPublicKeys NewKeys,
    DateTimeOffset RotatedAtUtc,
    byte[] Signature);

public sealed record BrainEnvelope(
    BrainId From,
    BrainId To,
    byte[] Ciphertext,
    byte[] Signature,
    string MessageId,
    string? ReplyToMessageId = null,
    byte[]? EphemeralPublicKey = null,
    byte[]? Nonce = null,
    byte[]? Tag = null,
    DateTimeOffset? SentAtUtc = null,
    bool OneWay = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] BrainPublicKeys? SenderPublicKeys = null);

public interface IBrainEnvelopeReceiver
{
    Task<BrainEnvelope> DeliverAsync(BrainEnvelope envelope, CancellationToken cancellationToken = default);
}

public interface IBrainKeySigner
{
    ValueTask<BrainPublicKeys> GetPublicKeysAsync(BrainId brainId, CancellationToken ct = default);

    ValueTask<byte[]> SignDataAsync(BrainId brainId, ReadOnlyMemory<byte> data, CancellationToken ct = default);

    ValueTask<byte[]> DeriveSharedSecretAsync(BrainId brainId, ReadOnlyMemory<byte> peerEphemeralPublicKeySpki, CancellationToken ct = default);
}

public interface IBrainKeyDirectory
{
    ValueTask<BrainPublicKeys?> GetPinnedKeysAsync(BrainId brainId, CancellationToken ct = default);

    ValueTask<BrainPublicKeys?> GetPinnedKeysForAsync(BrainId localBrain, BrainId remoteBrain, CancellationToken ct = default)
        => GetPinnedKeysAsync(remoteBrain, ct);

    ValueTask PinAsync(BrainId brainId, BrainPublicKeys publicKeys, CancellationToken ct = default);

    ValueTask PinForAsync(BrainId? localBrain, BrainId remoteBrain, BrainPublicKeys publicKeys, CancellationToken ct = default)
        => PinAsync(remoteBrain, publicKeys, ct);

    ValueTask<IDisposable> BeginTransientHandshakeKeyAsync(BrainId localBrain, BrainId remoteBrain, BrainPublicKeys candidateKeys, CancellationToken ct = default);

    ValueTask RotateAsync(BrainKeyRotationProof proof, CancellationToken ct = default);
}

public static class BrainPublicKeyValidation
{
    public const string NistP256Oid = "1.2.840.10045.3.1.7";

    public static void ValidateNistP256SigningKey(ReadOnlySpan<byte> spki)
    {
        if (spki.IsEmpty) { throw new CryptographicException("Signing public key cannot be empty."); }
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(spki, out var bytesRead);
        if (bytesRead != spki.Length || key.KeySize != 256)
        {
            throw new CryptographicException("Signing public key must be a valid NIST P-256 SPKI DER key.");
        }
        var parameters = key.ExportParameters(includePrivateParameters: false);
        if (!string.Equals(parameters.Curve.Oid?.Value, NistP256Oid, StringComparison.Ordinal))
        {
            throw new CryptographicException($"Signing public key curve OID '{parameters.Curve.Oid?.Value}' is not NIST P-256.");
        }
    }

    public static void ValidateNistP256ExchangeKey(ReadOnlySpan<byte> spki)
    {
        if (spki.IsEmpty) { throw new CryptographicException("Exchange public key cannot be empty."); }
        using var key = ECDiffieHellman.Create();
        key.ImportSubjectPublicKeyInfo(spki, out var bytesRead);
        if (bytesRead != spki.Length || key.KeySize != 256)
        {
            throw new CryptographicException("Exchange public key must be a valid NIST P-256 SPKI DER key.");
        }
        var parameters = key.ExportParameters(includePrivateParameters: false);
        if (!string.Equals(parameters.Curve.Oid?.Value, NistP256Oid, StringComparison.Ordinal))
        {
            throw new CryptographicException($"Exchange public key curve OID '{parameters.Curve.Oid?.Value}' is not NIST P-256.");
        }
    }

    public static void ValidateNistP256(BrainPublicKeys publicKeys)
    {
        ArgumentNullException.ThrowIfNull(publicKeys);
        ValidateNistP256SigningKey(publicKeys.SigningKey);
        ValidateNistP256ExchangeKey(publicKeys.ExchangeKey);
    }
}
