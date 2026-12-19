using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody.Ephemeral;

public sealed class EphemeralRamMasterKeyCustody : IHostMasterKeyCustody, IDisposable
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

    public MasterKeyCustodyKind Kind => MasterKeyCustodyKind.EphemeralRam;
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
                Aead.Encrypt(derived, nonce, secret, frame.AsSpan(Aead.NonceSize + Aead.TagSize), frame.AsSpan(Aead.NonceSize, Aead.TagSize), aad);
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

        return _rootKey.UseSecret(root => DecryptWithRoot(root, accountId, context, wrapped));
    }

    private static byte[] DecryptWithRoot(ReadOnlySpan<byte> root, string accountId, string context, byte[] wrapped)
    {
        Span<byte> derived = stackalloc byte[Aead.KeySize];
        DeriveAccountKey(root, accountId, derived);
        try
        {
            var plain = new byte[wrapped.Length - (Aead.NonceSize + Aead.TagSize)];
            Aead.Decrypt(
                derived,
                wrapped.AsSpan(0, Aead.NonceSize),
                wrapped.AsSpan(Aead.NonceSize + Aead.TagSize),
                wrapped.AsSpan(Aead.NonceSize, Aead.TagSize),
                plain,
                BuildAad(accountId, context));
            return plain;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derived);
        }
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
