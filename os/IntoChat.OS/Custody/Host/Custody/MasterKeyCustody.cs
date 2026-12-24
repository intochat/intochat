using System.Security.Cryptography;
using System.Text;
using IntoChat.Cryptography;

namespace IntoChat.Host.Custody;

public interface IMasterKeyCustody
{
    byte[] Wrap(string accountId, string context, byte[] secret);
    byte[] Unwrap(string accountId, string context, byte[] wrapped);
}

public enum MasterKeyCustodyKind
{
    Configured = 0,
    Tpm = 1,
    File = 2,
    EphemeralRam = 3,
}

public sealed class MasterKeyCustody(IRootKeyStore store) : IMasterKeyCustody
{
    private readonly Lazy<byte[]> _root = new((store ?? throw new ArgumentNullException(nameof(store))).GetOrCreateRootKey);

    public byte[] Wrap(string accountId, string context, byte[] secret)
        => Transform(accountId, context, secret, seal: true);

    public byte[] Unwrap(string accountId, string context, byte[] wrapped)
        => Transform(accountId, context, wrapped, seal: false);

    private byte[] Transform(string accountId, string context, byte[] payload, bool seal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        ArgumentNullException.ThrowIfNull(payload);

        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, _root.Value, 32, info: Encoding.UTF8.GetBytes($"master|{accountId}"));
        try
        {
            return seal ? Aead.SealFrame(key, context, payload) : Aead.OpenFrame(key, context, payload);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}

public sealed class ConfiguredMasterKeyCustody(byte[] root) : IMasterKeyCustody
{
    private readonly MasterKeyCustody _inner = new(new ConfiguredRootKeyStore(root));

    public byte[] Wrap(string accountId, string context, byte[] secret) => _inner.Wrap(accountId, context, secret);
    public byte[] Unwrap(string accountId, string context, byte[] wrapped) => _inner.Unwrap(accountId, context, wrapped);
}

public sealed class FileMasterKeyCustody(string directory) : IMasterKeyCustody
{
    private readonly MasterKeyCustody _inner = new(new FileRootKeyStore(directory));

    public byte[] Wrap(string accountId, string context, byte[] secret) => _inner.Wrap(accountId, context, secret);
    public byte[] Unwrap(string accountId, string context, byte[] wrapped) => _inner.Unwrap(accountId, context, wrapped);
}
