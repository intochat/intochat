using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;

namespace DigitalBrain.Tests.Unit.Cryptography;

// The layouts are checked against AesGcm directly, not against Aead, so a change to Aead's byte order fails here.
public sealed class AeadFacts
{
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(b => (byte)b).ToArray();
    private static readonly byte[] Plain = Encoding.UTF8.GetBytes("plaintext");

    [Fact]
    public void Seal_writes_the_version_byte_then_nonce_ciphertext_tag_bound_to_the_context()
    {
        var sealedBytes = Aead.Seal(Key, "ctx", Plain);
        Assert.Equal(Aead.Version, sealedBytes[0]);
        Assert.Equal(1 + 12 + Plain.Length + 16, sealedBytes.Length);
        Assert.Equal(Plain, RawOpen(sealedBytes.AsSpan(1), "ctx"));
        Assert.Equal(Plain, Aead.Open(Key, "ctx", sealedBytes));
    }

    [Fact]
    public void The_frame_is_nonce_ciphertext_tag_with_no_version()
    {
        var frame = Aead.SealFrame(Key, "brain-store|b1|1|log", Plain);
        Assert.Equal(12 + Plain.Length + 16, frame.Length);
        Assert.Equal(Plain, RawOpen(frame, "brain-store|b1|1|log"));
        Assert.Equal(Plain, Aead.OpenFrame(Key, "brain-store|b1|1|log", frame));
    }

    [Fact]
    public void The_legacy_tag_first_layout_opens_with_or_without_associated_data()
    {
        Assert.Equal(Plain, Aead.OpenLegacyTagFirst(Key, null, RawSealTagFirst(Plain, null)));
        Assert.Equal(Plain, Aead.OpenLegacyTagFirst(Key, "ctx", RawSealTagFirst(Plain, "ctx")));
        Assert.ThrowsAny<CryptographicException>(() => Aead.OpenLegacyTagFirst(Key, null, RawSealTagFirst(Plain, "ctx")));
    }

    [Fact]
    public void Another_context_another_key_a_flipped_bit_or_truncation_fails_authentication()
    {
        var sealedBytes = Aead.Seal(Key, "vault/alice/a", Plain);
        Assert.Throws<AuthenticationTagMismatchException>(() => Aead.Open(Key, "vault/alice/b", sealedBytes));
        Assert.Throws<AuthenticationTagMismatchException>(() => Aead.Open(Aead.NewKey(), "vault/alice/a", sealedBytes));
        var flipped = (byte[])sealedBytes.Clone();
        flipped[^1] ^= 1;
        Assert.Throws<AuthenticationTagMismatchException>(() => Aead.Open(Key, "vault/alice/a", flipped));
        Assert.Throws<AuthenticationTagMismatchException>(() => Aead.Open(Key, "vault/alice/a", sealedBytes.AsSpan(0, 20)));
        Assert.Throws<AuthenticationTagMismatchException>(() => Aead.OpenFrame(Key, "c", new byte[27]));
    }

    [Fact]
    public void A_frame_does_not_open_as_the_versioned_layout()
    {
        var frame = Aead.SealFrame(Key, "ctx", Plain);
        frame[0] = 0x01;
        Assert.Throws<AuthenticationTagMismatchException>(() => Aead.Open(Key, "ctx", frame));
    }

    [Fact]
    public void A_key_that_is_not_32_bytes_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Aead.Seal(new byte[16], "ctx", Plain));
    }

    private static byte[] RawOpen(ReadOnlySpan<byte> frame, string context)
    {
        var plain = new byte[frame.Length - 28];
        using var aes = new AesGcm(Key, 16);
        aes.Decrypt(frame[..12], frame[12..^16], frame[^16..], plain, Encoding.UTF8.GetBytes(context));
        return plain;
    }

    private static byte[] RawSealTagFirst(byte[] plain, string? context)
    {
        var output = new byte[28 + plain.Length];
        RandomNumberGenerator.Fill(output.AsSpan(0, 12));
        using var aes = new AesGcm(Key, 16);
        aes.Encrypt(output.AsSpan(0, 12), plain, output.AsSpan(28), output.AsSpan(12, 16), context is null ? null : Encoding.UTF8.GetBytes(context));
        return output;
    }
}
