using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;

namespace IntoChat.Sdk.Identity.Relay;

internal static class BrainEnvelopeCodec
{
    private static ReadOnlySpan<byte> HkdfInfo => "DigitalBrain.BrainEnvelope.v1"u8;

    internal readonly record struct SealedPayload(
        byte[] EphemeralPublicKey,
        byte[] Nonce,
        byte[] Tag,
        byte[] Ciphertext,
        byte[] SigningInput);

    public static SealedPayload Encrypt(
        BrainId from,
        BrainId to,
        string messageId,
        ReadOnlySpan<byte> plaintext,
        BrainPublicKeys recipientPublicKeys,
        string? replyToMessageId,
        DateTimeOffset sentAtUtc,
        bool oneWay)
    {
        var associatedData = BuildAssociatedData(from, to, messageId, replyToMessageId, sentAtUtc, oneWay);
        var (ephemeralPublicKey, nonce, tag, ciphertext) = EciesP256Sealer.Encrypt(
            recipientPublicKeys.ExchangeKey, plaintext, associatedData, HkdfInfo);
        var signingInput = BuildSigningInput(associatedData, ephemeralPublicKey, nonce, tag, ciphertext);
        return new SealedPayload(ephemeralPublicKey, nonce, tag, ciphertext, signingInput);
    }

    public static void VerifySignatureAndFields(BrainEnvelope envelope, BrainPublicKeys expectedSenderPublicKeys)
    {
        if (string.IsNullOrEmpty(envelope.MessageId)
            || envelope.EphemeralPublicKey is null
            || envelope.Nonce is null || envelope.Nonce.Length != EciesP256Sealer.NonceSize
            || envelope.Tag is null || envelope.Tag.Length != EciesP256Sealer.TagSize
            || envelope.Ciphertext is null
            || envelope.Signature is null)
        {
            throw new CryptographicException("BrainEnvelope is missing required cryptographic fields.");
        }
        var aad = BuildAssociatedData(envelope.From, envelope.To, envelope.MessageId, envelope.ReplyToMessageId, envelope.SentAtUtc, envelope.OneWay);
        var signingInput = BuildSigningInput(aad, envelope.EphemeralPublicKey, envelope.Nonce, envelope.Tag, envelope.Ciphertext);
        EciesP256Sealer.VerifyP256Signature(expectedSenderPublicKeys.SigningKey, signingInput, envelope.Signature, "BrainEnvelope signature verification failed.");
    }

    public static byte[] Decrypt(BrainEnvelope envelope, byte[] sharedSecret)
    {
        var aad = BuildAssociatedData(envelope.From, envelope.To, envelope.MessageId, envelope.ReplyToMessageId, envelope.SentAtUtc, envelope.OneWay);
        return EciesP256Sealer.Decrypt(sharedSecret, envelope.Nonce!, envelope.Ciphertext, envelope.Tag!, aad, HkdfInfo);
    }

    private static byte[] BuildAssociatedData(
        BrainId from, BrainId to, string messageId, string? replyToMessageId, DateTimeOffset? sentAtUtc, bool oneWay)
    {
        var fromBytes = Encoding.UTF8.GetBytes(from.Value ?? string.Empty);
        var toBytes = Encoding.UTF8.GetBytes(to.Value ?? string.Empty);
        var idBytes = Encoding.UTF8.GetBytes(messageId);
        var replyBytes = replyToMessageId is null ? [] : Encoding.UTF8.GetBytes(replyToMessageId);
        var total = 4 + fromBytes.Length + 4 + toBytes.Length + 4 + idBytes.Length + 4 + replyBytes.Length + 1 + 8 + 1;
        var buffer = new byte[total];
        var offset = 0;
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, fromBytes);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, toBytes);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, idBytes);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, replyBytes);
        buffer[offset++] = sentAtUtc.HasValue ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt64BigEndian(buffer.AsSpan(offset, 8), sentAtUtc?.ToUniversalTime().UtcTicks ?? 0L);
        offset += 8;
        buffer[offset] = oneWay ? (byte)1 : (byte)0;
        return buffer;
    }

    private static byte[] BuildSigningInput(
        byte[] associatedData, byte[] ephemeralPublicKey, byte[] nonce, byte[] tag, byte[] ciphertext)
    {
        var total = associatedData.Length + 4 + ephemeralPublicKey.Length + 4 + nonce.Length + 4 + tag.Length + 4 + ciphertext.Length;
        var buffer = new byte[total];
        var offset = 0;
        BinaryFrameWriter.WriteFixed(buffer, ref offset, associatedData);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, ephemeralPublicKey);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, nonce);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, tag);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, ciphertext);
        return buffer;
    }
}
