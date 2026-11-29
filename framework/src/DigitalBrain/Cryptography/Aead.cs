using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Cryptography;

/// <summary>
/// AES-256-GCM, the one authenticated cipher in DigitalBrain: a 32-byte key, a random 12-byte nonce, a 16-byte tag and associated
/// data that binds the sealed bytes to what they are, so a ciphertext moved to another record fails authentication.
/// </summary>
/// <remarks>
/// <para>Layouts, each fixed once data exists in it:</para>
/// <list type="bullet">
/// <item><see cref="Seal"/>/<see cref="Open"/>: version (1 byte, <see cref="Version"/>) | nonce | ciphertext | tag. New formats use it.</item>
/// <item><see cref="SealFrame"/>/<see cref="OpenFrame"/>: nonce | ciphertext | tag, unversioned. Brain-log segments and snapshots and
/// master-key custody are stored in it; it never changes.</item>
/// <item><see cref="OpenLegacyTagFirst"/>: nonce | tag | ciphertext, read only, for records written before the versioned layout.</item>
/// <item><see cref="Encrypt"/>/<see cref="Decrypt"/>: detached nonce and tag, for wire formats that frame their own fields.</item>
/// </list>
/// </remarks>
public static class Aead
{
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;

    /// <summary>The version byte <see cref="Seal"/> writes. The unversioned tag-first layout before it counts as version 1.</summary>
    public const byte Version = 2;

    private const int FrameOverhead = NonceSize + TagSize;

    public static byte[] NewKey() => RandomNumberGenerator.GetBytes(KeySize);

    /// <summary>Seals <paramref name="plaintext"/> in the versioned layout, bound to <paramref name="context"/>.</summary>
    public static byte[] Seal(ReadOnlySpan<byte> key, string context, ReadOnlySpan<byte> plaintext)
    {
        var sealedBytes = new byte[1 + FrameOverhead + plaintext.Length];
        sealedBytes[0] = Version;
        SealFrame(key, context, plaintext, sealedBytes.AsSpan(1));
        return sealedBytes;
    }

    /// <summary>Opens what <see cref="Seal"/> produced under the same key and context.</summary>
    /// <exception cref="AuthenticationTagMismatchException">The bytes are not this version, or another key, context or tampering.</exception>
    public static byte[] Open(ReadOnlySpan<byte> key, string context, ReadOnlySpan<byte> sealedBytes)
    {
        if (!IsVersioned(sealedBytes)) { throw new AuthenticationTagMismatchException($"The sealed bytes are not version {Version}."); }
        return OpenFrame(key, context, sealedBytes[1..]);
    }

    /// <summary>Whether <paramref name="sealedBytes"/> starts with <see cref="Version"/> and is long enough to be sealed in it.</summary>
    public static bool IsVersioned(ReadOnlySpan<byte> sealedBytes) => sealedBytes.Length >= 1 + FrameOverhead && sealedBytes[0] == Version;

    /// <summary>Seals <paramref name="plaintext"/> in the unversioned nonce | ciphertext | tag frame, bound to <paramref name="context"/>.</summary>
    public static byte[] SealFrame(ReadOnlySpan<byte> key, string context, ReadOnlySpan<byte> plaintext)
    {
        var sealedBytes = new byte[FrameOverhead + plaintext.Length];
        SealFrame(key, context, plaintext, sealedBytes);
        return sealedBytes;
    }

    /// <summary>Opens what <see cref="SealFrame"/> produced under the same key and context.</summary>
    /// <exception cref="AuthenticationTagMismatchException">Truncated bytes, another key, another context or tampering.</exception>
    public static byte[] OpenFrame(ReadOnlySpan<byte> key, string context, ReadOnlySpan<byte> sealedBytes)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (sealedBytes.Length < FrameOverhead) { throw new AuthenticationTagMismatchException("The sealed bytes are shorter than a nonce and a tag."); }
        var plaintext = new byte[sealedBytes.Length - FrameOverhead];
        Decrypt(key, sealedBytes[..NonceSize], sealedBytes[NonceSize..^TagSize], sealedBytes[^TagSize..], plaintext, Encoding.UTF8.GetBytes(context));
        return plaintext;
    }

    /// <summary>
    /// Opens the legacy nonce | tag | ciphertext layout. <paramref name="context"/> is the associated data it was sealed with, or
    /// <see langword="null"/> for records sealed with none.
    /// </summary>
    /// <exception cref="AuthenticationTagMismatchException">Truncated bytes, another key, another context or tampering.</exception>
    public static byte[] OpenLegacyTagFirst(ReadOnlySpan<byte> key, string? context, ReadOnlySpan<byte> sealedBytes)
    {
        if (sealedBytes.Length < FrameOverhead) { throw new AuthenticationTagMismatchException("The sealed bytes are shorter than a nonce and a tag."); }
        var plaintext = new byte[sealedBytes.Length - FrameOverhead];
        var associatedData = context is null ? default : Encoding.UTF8.GetBytes(context);
        Decrypt(key, sealedBytes[..NonceSize], sealedBytes[FrameOverhead..], sealedBytes[NonceSize..FrameOverhead], plaintext, associatedData);
        return plaintext;
    }

    // Encrypt and Decrypt take the nonce, ciphertext and tag as the caller frames them; the caller chooses the nonce.
    public static void Encrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext, Span<byte> tag,
        ReadOnlySpan<byte> associatedData = default)
    {
        using var aes = Cipher(key);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
    }

    /// <exception cref="AuthenticationTagMismatchException">Another key, other associated data or tampering.</exception>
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
