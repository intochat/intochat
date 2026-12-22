using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;

namespace DigitalBrain.Identity.Local.Vault;

public static class SecretCipher
{
    public static byte[] NewKey() => Aead.NewKey();

    public static string Seal(byte[] key, string context, string plaintext)
        => Convert.ToBase64String(Aead.Seal(key, context, Encoding.UTF8.GetBytes(plaintext)));

    public static string Open(byte[] key, string context, string sealedText) => Open(key, context, sealedText, out _);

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
            catch (AuthenticationTagMismatchException ex) when (ex is not null)
            {
                return OpenLegacy(sealedBytes, key, out legacy);
            }
        }
        return OpenLegacy(sealedBytes, key, out legacy);
    }

    private static string OpenLegacy(byte[] sealedBytes, byte[] key, out bool legacy)
    {
        var legacyPlaintext = Aead.OpenLegacyTagFirst(key, context: null, sealedBytes);
        legacy = true;
        return Encoding.UTF8.GetString(legacyPlaintext);
    }
}
