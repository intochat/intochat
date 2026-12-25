using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Host.Custody;

public interface IRootKeyProtector
{
    byte[] Protect(byte[] plaintext);
    byte[] Unprotect(byte[] ciphertext);
}

public sealed class DpapiRootKeyStore : IRootKeyStore
{
    public const string KeyFileName = "dpapi-master.key";
    public const int RootKeyBytes = 32;

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("IntoChat.OS.Host.Custody.DpapiUserMasterKey.v1");

    private readonly string _keyFilePath;
    private readonly IRootKeyProtector _protector;
    private readonly Lock _gate = new();
    private byte[]? _cached;

    [SupportedOSPlatform("windows")]
    public DpapiRootKeyStore(string? directory = null)
        : this(directory, WindowsDpapiRootKeyProtector.Instance)
    {
    }

    public DpapiRootKeyStore(string? directory, IRootKeyProtector protector)
    {
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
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

            var sealedBytes = _protector.Protect(created);
            _ = AtomicKeyFile.WriteOwnerOnly(_keyFilePath, sealedBytes, applyWindowsAcl: true, useUnixLink: false);
            CryptographicOperations.ZeroMemory(created);
            return ReadAndCacheLocked();
        }
    }

    private byte[] ReadAndCacheLocked()
    {
        var plain = _protector.Unprotect(File.ReadAllBytes(_keyFilePath));
        if (plain.Length != RootKeyBytes)
        {
            CryptographicOperations.ZeroMemory(plain);
            throw new CryptographicException($"DPAPI master key '{_keyFilePath}' must unseal to {RootKeyBytes} bytes.");
        }

        _cached = plain;
        return (byte[])_cached.Clone();
    }

    [SupportedOSPlatform("windows")]
    private sealed class WindowsDpapiRootKeyProtector : IRootKeyProtector
    {
        public static readonly WindowsDpapiRootKeyProtector Instance = new();
        public byte[] Protect(byte[] plaintext) => ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);
        public byte[] Unprotect(byte[] ciphertext) => ProtectedData.Unprotect(ciphertext, Entropy, DataProtectionScope.CurrentUser);
    }
}
