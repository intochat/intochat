using System.Security.Cryptography;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Cryptography;

namespace DigitalBrain.Testing.Conformance.Secrets;

// The kit's seal: Aead under a random per-instance key, bound to the context. Cipher = base64 of the Aead versioned layout.
internal sealed class KitSeal
{
    private readonly byte[] _key = Aead.NewKey();

    public string KeyId { get; } = $"memory-{Guid.NewGuid():N}";

    public SealedSecret Seal(string context, ReadOnlySpan<byte> plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        return new SealedSecret { Cipher = Convert.ToBase64String(Aead.Seal(_key, context, plaintext)), KeyId = KeyId };
    }

    // Null for another key, a malformed cipher, another context or tampering.
    public byte[]? Open(string context, SealedSecret sealedSecret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        ArgumentNullException.ThrowIfNull(sealedSecret);
        if (!string.Equals(sealedSecret.KeyId, KeyId, StringComparison.Ordinal)) { return null; }
        try
        {
            return Aead.Open(_key, context, Convert.FromBase64String(sealedSecret.Cipher ?? ""));
        }
        catch (FormatException)
        {
            return null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
