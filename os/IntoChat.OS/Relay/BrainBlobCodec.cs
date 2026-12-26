using IntoChat.Sdk.Identity.Keys;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Invocation;

internal static class BrainBlobCodec
{
    private const byte FormatVersion = 1;
    private const int Sha256Size = 32;
    private static ReadOnlySpan<byte> Magic => "DBLB"u8;
    private static ReadOnlySpan<byte> ContentDomain => "DigitalBrain.BrainBlob.v1"u8;
    private static ReadOnlySpan<byte> KeyWrapInfo => "DigitalBrain.BrainBlobKeyWrap.v1"u8;

    internal sealed record WrappedRecipientEntry(string RecipientBrainId, byte[] EphemeralPublicKeySpki, byte[] WrapNonce, byte[] WrapTag, byte[] WrappedKey);

    internal sealed record ParsedBlob(string SenderBrainId, byte[] ContentNonce, byte[] ContentTag, WrappedRecipientEntry RecipientEntry, byte[] Ciphertext);

    public static (byte[] HeaderBeforeSig, byte[] Ciphertext) PrepareSealedBlob(
        BrainId senderBrain, ReadOnlySpan<byte> plaintext, IReadOnlyList<(BrainId BrainId, BrainPublicKeys PublicKeys)> recipients)
    {
        var orderedRecipients = ValidateAndOrderRecipients(senderBrain, plaintext, recipients);
        var contentKey = new byte[EciesP256Sealer.KeySize];
        var contentNonce = RandomNumberGenerator.GetBytes(EciesP256Sealer.NonceSize);
        var contentTag = new byte[EciesP256Sealer.TagSize];
        var ciphertext = new byte[plaintext.Length];
        try
        {
            RandomNumberGenerator.Fill(contentKey);
            Aead.Encrypt(contentKey, contentNonce, plaintext, ciphertext, contentTag, BuildContentAad(senderBrain.Value, contentNonce));
            var wrapped = WrapRecipients(senderBrain.Value, contentKey, contentNonce, orderedRecipients);
            var headerBeforeSig = SerializeHeaderPrefix(senderBrain.Value, contentNonce, contentTag, SHA256.HashData(ciphertext), wrapped);
            return (headerBeforeSig, ciphertext);
        }
        finally { CryptographicOperations.ZeroMemory(contentKey); }
    }

    private static List<WrappedRecipientEntry> WrapRecipients(
        string senderBrain, byte[] contentKey, byte[] contentNonce, List<(string BrainId, BrainPublicKeys PublicKeys)> ordered)
    {
        var wrapped = new List<WrappedRecipientEntry>(ordered.Count);
        foreach (var (recipientId, publicKeys) in ordered)
        {
            var (ephemeralSpki, wrapNonce, wrapTag, wrappedKey) = EciesP256Sealer.Encrypt(
                publicKeys.ExchangeKey, contentKey, BuildWrapAad(senderBrain, recipientId, contentNonce), KeyWrapInfo);
            wrapped.Add(new WrappedRecipientEntry(recipientId, ephemeralSpki, wrapNonce, wrapTag, wrappedKey));
        }
        return wrapped;
    }

    public static byte[] AssembleContainer(byte[] headerBeforeSig, byte[] signature, byte[] ciphertext)
    {
        var total = headerBeforeSig.Length + 4 + signature.Length + ciphertext.Length;
        if (total > BrainBlobLimits.MaxBodyBytes)
        {
            throw new InvalidOperationException($"Sealed blob size ({total} bytes) exceeds maximum allowed relay size ({BrainBlobLimits.MaxBodyBytes} bytes).");
        }
        var result = new byte[total];
        var offset = 0;
        BinaryFrameWriter.WriteFixed(result, ref offset, headerBeforeSig);
        BinaryFrameWriter.WriteLengthPrefixed(result, ref offset, signature);
        BinaryFrameWriter.WriteFixed(result, ref offset, ciphertext);
        return result;
    }

    public static ParsedBlob ParseAndVerify(ReadOnlySpan<byte> sealedBlob, BrainId recipientBrain, BrainPublicKeys expectedSenderPublicKeys)
    {
        if (string.IsNullOrWhiteSpace(recipientBrain.Value)) { throw new ArgumentException("Recipient BrainId must be non-empty.", nameof(recipientBrain)); }
        BrainPublicKeyValidation.ValidateNistP256SigningKey(expectedSenderPublicKeys.SigningKey);
        var minSize = Magic.Length + 1 + 4 + EciesP256Sealer.NonceSize + EciesP256Sealer.TagSize + Sha256Size + 2 + 4;
        if (sealedBlob.Length < minSize || !sealedBlob[..Magic.Length].SequenceEqual(Magic) || sealedBlob[Magic.Length] != FormatVersion)
        {
            throw new CryptographicException("Sealed blob has a malformed or unsupported format header.");
        }
        var offset = Magic.Length + 1;
        var senderBrainId = Encoding.UTF8.GetString(BinaryFrameWriter.ReadLengthPrefixed(sealedBlob, ref offset, BrainBlobLimits.MaxRecipientBrainIdLength * 4, "Sealed blob sender"));
        if (string.IsNullOrWhiteSpace(senderBrainId)) { throw new CryptographicException("Sealed blob sender BrainId is empty."); }
        var contentNonce = BinaryFrameWriter.ReadFixed(sealedBlob, ref offset, EciesP256Sealer.NonceSize, "Sealed blob nonce");
        var contentTag = BinaryFrameWriter.ReadFixed(sealedBlob, ref offset, EciesP256Sealer.TagSize, "Sealed blob tag");
        var expectedSha256 = BinaryFrameWriter.ReadFixed(sealedBlob, ref offset, Sha256Size, "Sealed blob digest");
        var matchedRecipient = ReadRecipients(sealedBlob, ref offset, recipientBrain.Value);
        var signedHeaderLength = offset;
        var signature = BinaryFrameWriter.ReadLengthPrefixed(sealedBlob, ref offset, 512, "Sealed blob signature");
        var ciphertext = sealedBlob[offset..];
        VerifyBlobIntegrity(sealedBlob[..signedHeaderLength], ciphertext, expectedSha256, signature, expectedSenderPublicKeys.SigningKey);
        if (matchedRecipient is null) { throw new CryptographicException($"Brain '{recipientBrain.Value}' is not an authorized recipient of this sealed blob."); }
        BrainPublicKeyValidation.ValidateNistP256ExchangeKey(matchedRecipient.EphemeralPublicKeySpki);
        return new ParsedBlob(senderBrainId, contentNonce.ToArray(), contentTag.ToArray(), matchedRecipient, ciphertext.ToArray());
    }

    public static byte[] UnwrapAndDecrypt(ParsedBlob parsed, BrainId recipientBrain, byte[] sharedSecret)
    {
        var wrapAad = BuildWrapAad(parsed.SenderBrainId, recipientBrain.Value, parsed.ContentNonce);
        var contentKey = EciesP256Sealer.Decrypt(
            sharedSecret, parsed.RecipientEntry.WrapNonce, parsed.RecipientEntry.WrappedKey, parsed.RecipientEntry.WrapTag, wrapAad, KeyWrapInfo);
        try
        {
            var plaintext = new byte[parsed.Ciphertext.Length];
            Aead.Decrypt(contentKey, parsed.ContentNonce, parsed.Ciphertext, parsed.ContentTag, plaintext, BuildContentAad(parsed.SenderBrainId, parsed.ContentNonce));
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(contentKey);
        }
    }

    private static List<(string BrainId, BrainPublicKeys PublicKeys)> ValidateAndOrderRecipients(
        BrainId senderBrain, ReadOnlySpan<byte> plaintext, IReadOnlyList<(BrainId BrainId, BrainPublicKeys PublicKeys)> recipients)
    {
        if (string.IsNullOrWhiteSpace(senderBrain.Value)) { throw new ArgumentException("Sender BrainId must be non-empty.", nameof(senderBrain)); }
        ArgumentNullException.ThrowIfNull(recipients);
        if (recipients.Count is 0 or > BrainBlobLimits.MaxRecipients)
        {
            throw new ArgumentOutOfRangeException(nameof(recipients), recipients.Count, $"Recipients count must be between 1 and {BrainBlobLimits.MaxRecipients}.");
        }
        if (plaintext.Length > BrainBlobLimits.MaxBodyBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(plaintext), plaintext.Length, $"Plaintext exceeds maximum blob size of {BrainBlobLimits.MaxBodyBytes} bytes.");
        }
        var ordered = new List<(string BrainId, BrainPublicKeys PublicKeys)>(recipients.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (brainId, publicKeys) in recipients)
        {
            if (string.IsNullOrWhiteSpace(brainId.Value) || brainId.Value.Length > BrainBlobLimits.MaxRecipientBrainIdLength)
            {
                throw new ArgumentException("Each recipient BrainId must be non-empty and within length limits.", nameof(recipients));
            }
            if (!seen.Add(brainId.Value)) { throw new ArgumentException($"Duplicate recipient BrainId '{brainId.Value}'.", nameof(recipients)); }
            ArgumentNullException.ThrowIfNull(publicKeys);
            BrainPublicKeyValidation.ValidateNistP256ExchangeKey(publicKeys.ExchangeKey);
            ordered.Add((brainId.Value, publicKeys));
        }
        ordered.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.BrainId, b.BrainId));
        return ordered;
    }

    private static byte[] SerializeHeaderPrefix(
        string senderBrainId, byte[] contentNonce, byte[] contentTag, byte[] ciphertextSha256, List<WrappedRecipientEntry> recipients)
    {
        var senderBytes = Encoding.UTF8.GetBytes(senderBrainId);
        var recipientIdBytes = recipients.Select(static r => Encoding.UTF8.GetBytes(r.RecipientBrainId)).ToArray();
        var total = Magic.Length + 1 + 4 + senderBytes.Length + EciesP256Sealer.NonceSize + EciesP256Sealer.TagSize + Sha256Size + 2
            + recipients.Select((r, i) => 4 + recipientIdBytes[i].Length + 4 + r.EphemeralPublicKeySpki.Length + EciesP256Sealer.NonceSize + EciesP256Sealer.TagSize + EciesP256Sealer.KeySize).Sum();
        var buffer = new byte[total];
        var offset = 0;
        BinaryFrameWriter.WriteFixed(buffer, ref offset, Magic);
        buffer[offset++] = FormatVersion;
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, senderBytes);
        BinaryFrameWriter.WriteFixed(buffer, ref offset, contentNonce);
        BinaryFrameWriter.WriteFixed(buffer, ref offset, contentTag);
        BinaryFrameWriter.WriteFixed(buffer, ref offset, ciphertextSha256);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(offset, 2), (ushort)recipients.Count);
        offset += 2;
        for (var i = 0; i < recipients.Count; i++)
        {
            var entry = recipients[i];
            BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, recipientIdBytes[i]);
            BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, entry.EphemeralPublicKeySpki);
            BinaryFrameWriter.WriteFixed(buffer, ref offset, entry.WrapNonce);
            BinaryFrameWriter.WriteFixed(buffer, ref offset, entry.WrapTag);
            BinaryFrameWriter.WriteFixed(buffer, ref offset, entry.WrappedKey);
        }
        return buffer;
    }

    private static WrappedRecipientEntry? ReadRecipients(ReadOnlySpan<byte> sealedBlob, ref int offset, string recipientBrainId)
    {
        if (offset + 2 > sealedBlob.Length) { throw new CryptographicException("Sealed blob recipient count is truncated."); }
        var count = BinaryPrimitives.ReadUInt16BigEndian(sealedBlob.Slice(offset, 2));
        offset += 2;
        if (count == 0 || count > BrainBlobLimits.MaxRecipients)
        {
            throw new CryptographicException($"Sealed blob recipient count {count} is out of bounds.");
        }
        WrappedRecipientEntry? matched = null;
        for (var i = 0; i < count; i++)
        {
            var id = Encoding.UTF8.GetString(BinaryFrameWriter.ReadLengthPrefixed(sealedBlob, ref offset, BrainBlobLimits.MaxRecipientBrainIdLength * 4, "Recipient BrainId"));
            var spki = BinaryFrameWriter.ReadLengthPrefixed(sealedBlob, ref offset, 512, "Recipient ephemeral key");
            var nonce = BinaryFrameWriter.ReadFixed(sealedBlob, ref offset, EciesP256Sealer.NonceSize, "Wrap nonce");
            var tag = BinaryFrameWriter.ReadFixed(sealedBlob, ref offset, EciesP256Sealer.TagSize, "Wrap tag");
            var key = BinaryFrameWriter.ReadFixed(sealedBlob, ref offset, EciesP256Sealer.KeySize, "Wrapped key");
            if (matched is null && string.Equals(id, recipientBrainId, StringComparison.Ordinal))
            {
                matched = new WrappedRecipientEntry(id, spki.ToArray(), nonce.ToArray(), tag.ToArray(), key.ToArray());
            }
        }
        return matched;
    }

    private static void VerifyBlobIntegrity(
        ReadOnlySpan<byte> signedHeader,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> expectedSha256,
        ReadOnlySpan<byte> signature,
        byte[] signingKeySpki)
    {
        Span<byte> actualSha256 = stackalloc byte[Sha256Size];
        SHA256.HashData(ciphertext, actualSha256);
        if (!CryptographicOperations.FixedTimeEquals(actualSha256, expectedSha256))
        {
            throw new CryptographicException("Sealed blob ciphertext integrity check failed.");
        }
        EciesP256Sealer.VerifyP256Signature(signingKeySpki, signedHeader, signature, "Sealed blob sender signature verification failed.");
    }

    private static byte[] BuildContentAad(string senderBrainId, byte[] contentNonce)
    {
        var senderBytes = Encoding.UTF8.GetBytes(senderBrainId);
        var buffer = new byte[4 + ContentDomain.Length + 4 + senderBytes.Length + contentNonce.Length];
        var offset = 0;
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, ContentDomain);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, senderBytes);
        BinaryFrameWriter.WriteFixed(buffer, ref offset, contentNonce);
        return buffer;
    }

    private static byte[] BuildWrapAad(string senderBrainId, string recipientBrainId, byte[] contentNonce)
    {
        var senderBytes = Encoding.UTF8.GetBytes(senderBrainId);
        var recipientBytes = Encoding.UTF8.GetBytes(recipientBrainId);
        var buffer = new byte[4 + KeyWrapInfo.Length + 4 + senderBytes.Length + 4 + recipientBytes.Length + contentNonce.Length];
        var offset = 0;
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, KeyWrapInfo);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, senderBytes);
        BinaryFrameWriter.WriteLengthPrefixed(buffer, ref offset, recipientBytes);
        BinaryFrameWriter.WriteFixed(buffer, ref offset, contentNonce);
        return buffer;
    }
}
