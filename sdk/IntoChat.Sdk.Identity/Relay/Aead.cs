using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Sdk.Identity.Relay;

public static class Aead
{
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;

    public const byte Version = 2;

    private const int FrameOverhead = NonceSize + TagSize;

    public static byte[] NewKey() => RandomNumberGenerator.GetBytes(KeySize);

    public static byte[] Seal(ReadOnlySpan<byte> key, string context, ReadOnlySpan<byte> plaintext)
    {
        var sealedBytes = new byte[1 + FrameOverhead + plaintext.Length];
        sealedBytes[0] = Version;
        SealFrame(key, context, plaintext, sealedBytes.AsSpan(1));
        return sealedBytes;
    }

    public static byte[] Open(ReadOnlySpan<byte> key, string context, ReadOnlySpan<byte> sealedBytes)
    {
        if (!IsVersioned(sealedBytes)) { throw new AuthenticationTagMismatchException($"The sealed bytes are not version {Version}."); }
        return OpenFrame(key, context, sealedBytes[1..]);
    }

    public static bool IsVersioned(ReadOnlySpan<byte> sealedBytes) => sealedBytes.Length >= 1 + FrameOverhead && sealedBytes[0] == Version;

    public static byte[] SealFrame(ReadOnlySpan<byte> key, string context, ReadOnlySpan<byte> plaintext)
    {
        var sealedBytes = new byte[FrameOverhead + plaintext.Length];
        SealFrame(key, context, plaintext, sealedBytes);
        return sealedBytes;
    }

    public static byte[] OpenFrame(ReadOnlySpan<byte> key, string context, ReadOnlySpan<byte> sealedBytes)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (sealedBytes.Length < FrameOverhead) { throw new AuthenticationTagMismatchException("The sealed bytes are shorter than a nonce and a tag."); }
        var plaintext = new byte[sealedBytes.Length - FrameOverhead];
        Decrypt(key, sealedBytes[..NonceSize], sealedBytes[NonceSize..^TagSize], sealedBytes[^TagSize..], plaintext, Encoding.UTF8.GetBytes(context));
        return plaintext;
    }

    public static byte[] OpenLegacyTagFirst(ReadOnlySpan<byte> key, string? context, ReadOnlySpan<byte> sealedBytes)
    {
        if (sealedBytes.Length < FrameOverhead) { throw new AuthenticationTagMismatchException("The sealed bytes are shorter than a nonce and a tag."); }
        var plaintext = new byte[sealedBytes.Length - FrameOverhead];
        var associatedData = context is null ? default : Encoding.UTF8.GetBytes(context);
        Decrypt(key, sealedBytes[..NonceSize], sealedBytes[FrameOverhead..], sealedBytes[NonceSize..FrameOverhead], plaintext, associatedData);
        return plaintext;
    }

    public static void Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext, Span<byte> tag,
        ReadOnlySpan<byte> associatedData = default)
    {
        using var aes = Cipher(key);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
    }

    public static void Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag, Span<byte> plaintext,
        ReadOnlySpan<byte> associatedData = default)
    {
        using var aes = Cipher(key);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
    }

    private static void SealFrame(ReadOnlySpan<byte> key, string context, ReadOnlySpan<byte> plaintext, Span<byte> frame)
    {
        ArgumentNullException.ThrowIfNull(context);
        var nonce = frame[..NonceSize];
        RandomNumberGenerator.Fill(nonce);
        Encrypt(key, nonce, plaintext, frame[NonceSize..^TagSize], frame[^TagSize..], Encoding.UTF8.GetBytes(context));
    }

    private static AesGcm Cipher(ReadOnlySpan<byte> key)
    {
        if (key.Length != KeySize) { throw new ArgumentException($"An AES-256-GCM key is {KeySize} bytes.", nameof(key)); }
        return new AesGcm(key, TagSize);
    }
}
