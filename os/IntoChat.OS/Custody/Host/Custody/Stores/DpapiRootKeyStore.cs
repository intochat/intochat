using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Host.Custody;

public sealed class DpapiRootKeyStore : IRootKeyStore
{
    public const string KeyFileName = "dpapi-master.key";
    public const int RootKeyBytes = 32;

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("IntoChat.OS.Host.Custody.DpapiUserMasterKey.v1");

    private readonly string _keyFilePath;
    private readonly Func<byte[], byte[]> _protect;
    private readonly Func<byte[], byte[]> _unprotect;
    private readonly Lock _gate = new();
    private byte[]? _cached;

    [SupportedOSPlatform("windows")]
    public DpapiRootKeyStore(string? directory = null)
        : this(directory, SealCurrentUserDpapi, OpenCurrentUserDpapi)
    {
    }

    public DpapiRootKeyStore(
        string? directory,
        Func<byte[], byte[]> protect,
        Func<byte[], byte[]> unprotect)
    {
        _protect = protect ?? throw new ArgumentNullException(nameof(protect));
        _unprotect = unprotect ?? throw new ArgumentNullException(nameof(unprotect));
        var resolvedDir = string.IsNullOrWhiteSpace(directory) ? FileRootKeyStore.DefaultDirectory() : Path.GetFullPath(directory);
        _keyFilePath = Path.Combine(resolvedDir, KeyFileName);
    }

    public string KeyFilePath => _keyFilePath;

    public byte[] GetOrCreateRootKey()
    {
        lock (_gate)
        {
            if (_cached is not null)
            {
                return (byte[])_cached.Clone();
            }

            if (File.Exists(_keyFilePath))
            {
                return ReadAndCacheLocked();
            }

            var created = RandomNumberGenerator.GetBytes(RootKeyBytes);
            var dir = Path.GetDirectoryName(_keyFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                _ = System.IO.Directory.CreateDirectory(dir);
            }

            var sealedBytes = _protect(created);
            _ = AtomicKeyFile.WriteOwnerOnly(_keyFilePath, sealedBytes, applyWindowsAcl: true, useUnixLink: false);
            CryptographicOperations.ZeroMemory(created);
            return ReadAndCacheLocked();
        }
    }

    private byte[] ReadAndCacheLocked()
    {
        var plain = _unprotect(File.ReadAllBytes(_keyFilePath));
        if (plain.Length != RootKeyBytes)
        {
            CryptographicOperations.ZeroMemory(plain);
            throw new CryptographicException($"DPAPI master key '{_keyFilePath}' must unseal to {RootKeyBytes} bytes.");
        }

        _cached = plain;
        return (byte[])_cached.Clone();
    }

    [SupportedOSPlatform("windows")]
    private static byte[] SealCurrentUserDpapi(byte[] plaintext)
        => ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] OpenCurrentUserDpapi(byte[] ciphertext)
        => ProtectedData.Unprotect(ciphertext, Entropy, DataProtectionScope.CurrentUser);
}
