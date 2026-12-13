using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody.Ephemeral;

/// <summary>
/// Mode A (<c>intochat.mode=ephemeral</c>) Amnesic Live USB master-key custody:
/// holds the 256-bit root key purely inside a non-swappable <see cref="PinnedSecretBuffer"/> (<c>mlock</c> + <c>MADV_DONTDUMP</c>).
/// Calling <see cref="Zeroize"/> wipes the locked DRAM page synchronously and permanently locks out all subsequent <see cref="Wrap"/>/<see cref="Unwrap"/> operations.
/// </summary>
public sealed class EphemeralRamMasterKeyCustody : IMasterKeyCustody, IDisposable
{
    private readonly PinnedSecretBuffer _rootKey;

    public EphemeralRamMasterKeyCustody()
    {
        Span<byte> generated = stackalloc byte[Aead.KeySize];
        RandomNumberGenerator.Fill(generated);
        try
        {
            _rootKey = new PinnedSecretBuffer(generated);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(generated);
        }
    }

    public EphemeralRamMasterKeyCustody(ReadOnlySpan<byte> explicitRootKey)
    {
        if (explicitRootKey.Length != Aead.KeySize)
        {
            throw new ArgumentException($"Ephemeral root key must be {Aead.KeySize} bytes.", nameof(explicitRootKey));
        }

        _rootKey = new PinnedSecretBuffer(explicitRootKey);
    }

    public PinnedSecretBuffer Buffer => _rootKey;

    public bool IsZeroized => _rootKey.IsZeroized;

    public byte[] Wrap(string accountId, string context, byte[] secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secret);

        return _rootKey.UseSecret(root =>
        {
            Span<byte> derived = stackalloc byte[Aead.KeySize];
            DeriveAccountKey(root, accountId, derived);
            try
            {
                var aad = BuildAad(accountId, context);
                var frame = new byte[Aead.NonceSize + Aead.TagSize + secret.Length];
                var nonce = frame.AsSpan(0, Aead.NonceSize);
                RandomNumberGenerator.Fill(nonce);
                var tag = frame.AsSpan(Aead.NonceSize, Aead.TagSize);
                var cipher = frame.AsSpan(Aead.NonceSize + Aead.TagSize);
                Aead.Encrypt(derived, nonce, secret, cipher, tag, aad);
                return frame;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(derived);
            }
        });
    }

    public byte[] Unwrap(string accountId, string context, byte[] wrapped)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wrapped);

        if (wrapped.Length < Aead.NonceSize + Aead.TagSize)
        {
            throw new CryptographicException("Wrapped ephemeral secret is truncated.");
        }

        return _rootKey.UseSecret(root =>
        {
            Span<byte> derived = stackalloc byte[Aead.KeySize];
            DeriveAccountKey(root, accountId, derived);
            try
            {
                var aad = BuildAad(accountId, context);
                var nonce = wrapped.AsSpan(0, Aead.NonceSize);
                var tag = wrapped.AsSpan(Aead.NonceSize, Aead.TagSize);
                var cipher = wrapped.AsSpan(Aead.NonceSize + Aead.TagSize);
                var plain = new byte[cipher.Length];
                Aead.Decrypt(derived, nonce, cipher, tag, plain, aad);
                return plain;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(derived);
            }
        });
    }

    public void Zeroize() => _rootKey.Zeroize();

    public void ZeroizeAndLockout() => _rootKey.Zeroize();

    public void Dispose() => _rootKey.Dispose();

    private static void DeriveAccountKey(ReadOnlySpan<byte> root, string accountId, Span<byte> destination)
    {
        var info = Encoding.UTF8.GetBytes($"ephemeral-ram-v1|{accountId}");
        HKDF.DeriveKey(HashAlgorithmName.SHA256, root, destination, salt: default, info: info);
    }

    private static byte[] BuildAad(string accountId, string context)
        => Encoding.UTF8.GetBytes($"ephemeral-ram-aad-v1|{accountId}|{context}");
}
