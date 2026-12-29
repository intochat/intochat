using System.Security.Cryptography;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;

namespace IntoChat.Sdk.Identity.Relay;

internal static class EciesP256Sealer
{
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const int KeySize = 32;

    public static byte[] DeriveSharedSecret(BrainKeyPair recipientKeys, ReadOnlySpan<byte> ephemeralPublicKeySpki)
    {
        using var ephemeralPublic = ECDiffieHellman.Create();
        ephemeralPublic.ImportSubjectPublicKeyInfo(ephemeralPublicKeySpki, out _);
        return recipientKeys.ExchangeKey.DeriveRawSecretAgreement(ephemeralPublic.PublicKey);
    }

    public static (byte[] EphemeralPublicKey, byte[] Nonce, byte[] Tag, byte[] Ciphertext) Encrypt(
        ReadOnlySpan<byte> recipientExchangeSpki,
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> associatedData,
        ReadOnlySpan<byte> hkdfInfo,
        ReadOnlySpan<byte> hkdfSalt = default)
    {
        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var recipientExchange = ECDiffieHellman.Create();
        recipientExchange.ImportSubjectPublicKeyInfo(recipientExchangeSpki, out _);

        var ephemeralPublicKey = ephemeral.ExportSubjectPublicKeyInfo();
        var nonce = new byte[NonceSize];
        RandomNumberGenerator.Fill(nonce);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        var effectiveSalt = hkdfSalt.IsEmpty ? nonce : hkdfSalt;

        EncryptWithEcdh(ephemeral, recipientExchange.PublicKey, plaintext, associatedData, hkdfInfo, effectiveSalt, nonce, ciphertext, tag);
        return (ephemeralPublicKey, nonce, tag, ciphertext);
    }

    private static void EncryptWithEcdh(
        ECDiffieHellman ephemeral,
        ECDiffieHellmanPublicKey recipientPublic,
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> associatedData,
        ReadOnlySpan<byte> hkdfInfo,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> nonce,
        Span<byte> ciphertext,
        Span<byte> tag)
    {
        byte[]? sharedSecret = null;
        var aesKey = new byte[KeySize];
        try
        {
            sharedSecret = ephemeral.DeriveRawSecretAgreement(recipientPublic);
            HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, aesKey, salt: salt, info: hkdfInfo);
            Aead.Encrypt(aesKey, nonce, plaintext, ciphertext, tag, associatedData);
        }
        finally
        {
            if (sharedSecret is not null) { CryptographicOperations.ZeroMemory(sharedSecret); }
            CryptographicOperations.ZeroMemory(aesKey);
        }
    }

    public static byte[] Decrypt(
        ReadOnlySpan<byte> sharedSecret,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        ReadOnlySpan<byte> associatedData,
        ReadOnlySpan<byte> hkdfInfo,
        ReadOnlySpan<byte> hkdfSalt = default)
    {
        var plaintext = new byte[ciphertext.Length];
        var aesKey = new byte[KeySize];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, aesKey, salt: hkdfSalt.IsEmpty ? nonce : hkdfSalt, info: hkdfInfo);
            Aead.Decrypt(aesKey, nonce, ciphertext, tag, plaintext, associatedData);
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(aesKey);
        }
    }

    public static void VerifyP256Signature(byte[] signingKeySpki, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, string failureMessage)
    {
        using var verifier = ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(signingKeySpki, out _);
        if (!verifier.VerifyData(data, signature, HashAlgorithmName.SHA256))
        {
            throw new CryptographicException(failureMessage);
        }
    }
}
