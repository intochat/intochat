using System.Text;

namespace IntoChat.Host.Custody;

public sealed class ConfiguredRootKeyStore : IRootKeyStore
{
    private readonly byte[] _root;

    public ConfiguredRootKeyStore(byte[] root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (root.Length == 0)
        {
            throw new ArgumentException("Master key cannot be empty.", nameof(root));
        }

        _root = (byte[])root.Clone();
    }

    public ConfiguredRootKeyStore(string masterKey)
        : this(Encoding.UTF8.GetBytes(
            string.IsNullOrWhiteSpace(masterKey)
                ? throw new ArgumentException("Master key cannot be empty.", nameof(masterKey))
                : masterKey))
    {
    }

    public byte[] GetOrCreateRootKey() => (byte[])_root.Clone();
}
