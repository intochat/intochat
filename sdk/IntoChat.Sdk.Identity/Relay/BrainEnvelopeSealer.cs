using System.Security.Cryptography;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;

namespace IntoChat.Sdk.Identity.Relay;

public static class BrainEnvelopeSealer
{
    public static readonly TimeSpan DefaultMaxClockSkew = TimeSpan.FromMinutes(5);

    public static BrainEnvelope Seal(
        BrainId from,
        BrainId to,
        string messageId,
        ReadOnlySpan<byte> plaintext,
        BrainKeyPair senderKeys,
        BrainPublicKeys recipientPublicKeys,
        string? replyToMessageId = null,
        DateTimeOffset? sentAtUtc = null,
        bool oneWay = false,
        TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(messageId);
        ArgumentNullException.ThrowIfNull(senderKeys);
        ArgumentNullException.ThrowIfNull(recipientPublicKeys);
        var timestamp = (sentAtUtc ?? (clock ?? TimeProvider.System).GetUtcNow()).ToUniversalTime();
        var prepared = BrainEnvelopeCodec.Encrypt(from, to, messageId, plaintext, recipientPublicKeys, replyToMessageId, timestamp, oneWay);
        var signature = senderKeys.SigningKey.SignData(prepared.SigningInput, HashAlgorithmName.SHA256);
        return new BrainEnvelope(from, to, prepared.Ciphertext, signature, messageId, replyToMessageId, prepared.EphemeralPublicKey, prepared.Nonce, prepared.Tag, timestamp, oneWay);
    }

    public static async ValueTask<BrainEnvelope> SealAsync(
        BrainId from,
        BrainId to,
        string messageId,
        ReadOnlyMemory<byte> plaintext,
        IBrainKeySigner senderSigner,
        BrainPublicKeys recipientPublicKeys,
        string? replyToMessageId = null,
        DateTimeOffset? sentAtUtc = null,
        bool oneWay = false,
        CancellationToken ct = default,
        TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(messageId);
        ArgumentNullException.ThrowIfNull(senderSigner);
        ArgumentNullException.ThrowIfNull(recipientPublicKeys);
        var timestamp = (sentAtUtc ?? (clock ?? TimeProvider.System).GetUtcNow()).ToUniversalTime();
        var prepared = BrainEnvelopeCodec.Encrypt(from, to, messageId, plaintext.Span, recipientPublicKeys, replyToMessageId, timestamp, oneWay);
        var signature = await senderSigner.SignDataAsync(from, prepared.SigningInput, ct).ConfigureAwait(false);
        return new BrainEnvelope(from, to, prepared.Ciphertext, signature, messageId, replyToMessageId, prepared.EphemeralPublicKey, prepared.Nonce, prepared.Tag, timestamp, oneWay);
    }

    public static byte[] Open(BrainEnvelope envelope, BrainKeyPair recipientKeys, BrainPublicKeys expectedSenderPublicKeys)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(recipientKeys);
        ArgumentNullException.ThrowIfNull(expectedSenderPublicKeys);
        BrainEnvelopeCodec.VerifySignatureAndFields(envelope, expectedSenderPublicKeys);
        byte[]? sharedSecret = null;
        try
        {
            sharedSecret = EciesP256Sealer.DeriveSharedSecret(recipientKeys, envelope.EphemeralPublicKey!);
            return BrainEnvelopeCodec.Decrypt(envelope, sharedSecret);
        }
        finally
        {
            if (sharedSecret is not null) { CryptographicOperations.ZeroMemory(sharedSecret); }
        }
    }

    public static async ValueTask<byte[]> OpenAsync(
        BrainEnvelope envelope,
        IBrainKeySigner recipientSigner,
        BrainPublicKeys expectedSenderPublicKeys,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(recipientSigner);
        ArgumentNullException.ThrowIfNull(expectedSenderPublicKeys);
        BrainEnvelopeCodec.VerifySignatureAndFields(envelope, expectedSenderPublicKeys);
        byte[]? sharedSecret = null;
        try
        {
            sharedSecret = await recipientSigner.DeriveSharedSecretAsync(envelope.To, envelope.EphemeralPublicKey!, ct).ConfigureAwait(false);
            return BrainEnvelopeCodec.Decrypt(envelope, sharedSecret);
        }
        finally
        {
            if (sharedSecret is not null) { CryptographicOperations.ZeroMemory(sharedSecret); }
        }
    }
}
