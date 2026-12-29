using System.Security.Cryptography;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Sdk.Identity;

public static class P256Key
{
    private const string P256Oid = "1.2.840.10045.3.1.7";

    public static ECDsa ImportPublic(string spkiBase64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spkiBase64);
        var key = ECDsa.Create();
        try
        {
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(spkiBase64), out _);
            EnsureP256(key);
            return key;
        }
        catch { key.Dispose(); throw; }
    }

    public static ECDsa ImportPrivate(string encoded)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encoded);
        var trimmed = encoded.Trim();
        var key = ECDsa.Create();
        try
        {
            if (trimmed.StartsWith("-----BEGIN ", StringComparison.Ordinal))
            {
                key.ImportFromPem(trimmed);
            }
            else
            {
                var raw = Convert.FromBase64String(trimmed);
                key.ImportPkcs8PrivateKey(raw, out var read);
                if (read != raw.Length) { throw new CryptographicException("Trailing bytes in PKCS#8 private key."); }
            }

            EnsureP256(key);
            return key;
        }
        catch { key.Dispose(); throw; }
    }

    private static void EnsureP256(ECDsa key)
    {
        if (key.KeySize != 256 || !string.Equals(key.ExportParameters(false).Curve.Oid?.Value, P256Oid, StringComparison.Ordinal))
        {
            throw new CryptographicException("Expected a NIST P-256 key.");
        }
    }
}
