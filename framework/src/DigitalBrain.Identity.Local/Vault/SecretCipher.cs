using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;

namespace DigitalBrain.Identity.Local.Vault;

/// <summary>
/// The text form of a sealed vault or sealer secret: base64 of the <see cref="Aead"/> versioned layout (v2), bound to the secret's
/// context, so a ciphertext moved to another field fails authentication. <see cref="Open(byte[], string, string, out bool)"/> still
/// reads v1 (nonce | tag | ciphertext without associated data); an owner's next write re-seals it as v2.
/// </summary>
public static class SecretCipher
{
    /// <summary>Generates a random 256-bit symmetric key.</summary>
    public static byte[] NewKey() => Aead.NewKey();

    /// <summary>Seals <paramref name="plaintext"/> under <paramref name="key"/>, bound to <paramref name="context"/>.</summary>
    public static string Seal(byte[] key, string context, string plaintext)
        => Convert.ToBase64String(Aead.Seal(key, context, Encoding.UTF8.GetBytes(plaintext)));

    /// <summary>Opens a v2 secret sealed with <paramref name="context"/>, or a v1 secret.</summary>
    public static string Open(byte[] key, string context, string sealedText) => Open(key, context, sealedText, out _);

    /// <summary>Opens a v2 secret sealed with <paramref name="context"/>, or a v1 secret, saying which in <paramref name="legacy"/>.</summary>
    /// <exception cref="CryptographicException">Another key, another context, or tampering.</exception>
    public static string Open(byte[] key, string context, string sealedText, out bool legacy)
    {
        var sealedBytes = Convert.FromBase64String(sealedText);
        if (Aead.IsVersioned(sealedBytes))
        {
            try
            {
                var plaintext = Aead.Open(key, context, sealedBytes);
                legacy = false;
                return Encoding.UTF8.GetString(plaintext);
            }
            catch (AuthenticationTagMismatchException)
            {
                // A v1 record's random nonce can start with the version byte; it authenticates only as v1 below.
            }
        }

        // The v1 reader, kept for records sealed before the format changed.
        var legacyPlaintext = Aead.OpenLegacyTagFirst(key, context: null, sealedBytes);
        legacy = true;
        return Encoding.UTF8.GetString(legacyPlaintext);
    }
}
