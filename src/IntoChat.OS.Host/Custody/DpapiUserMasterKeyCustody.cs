using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody;

public sealed class DpapiUserMasterKeyCustody : IHostMasterKeyCustody
{
    public const string KeyFileName = "dpapi-master.key";
    public const int RootKeyBytes = 32;

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("IntoChat.OS.Host.Custody.DpapiUserMasterKey.v1");

    private readonly string _keyFilePath;
    private readonly Func<byte[], byte[]> _protect;
    private readonly Func<byte[], byte[]> _unprotect;
    private readonly Lock _gate = new();
    private byte[]? _cachedRootKey;

    [SupportedOSPlatform("windows")]
    public DpapiUserMasterKeyCustody(string? directory = null)
        : this(directory, SealCurrentUserDpapi, OpenCurrentUserDpapi)
    {
    }

    public DpapiUserMasterKeyCustody(
        string? directory,
        Func<byte[], byte[]> protect,
        Func<byte[], byte[]> unprotect)
    {
        ArgumentNullException.ThrowIfNull(protect);
        ArgumentNullException.ThrowIfNull(unprotect);
        var resolvedDir = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory() : Path.GetFullPath(directory);
        _keyFilePath = Path.Combine(resolvedDir, KeyFileName);
        _protect = protect;
        _unprotect = unprotect;
    }

    public MasterKeyCustodyKind Kind => MasterKeyCustodyKind.Configured;

    public string KeyFilePath => _keyFilePath;

    public static bool IsAvailable() => OperatingSystem.IsWindows();

    public byte[] Wrap(string accountId, string context, byte[] secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(secret);
        var accountKey = DeriveAccountMasterKey(accountId);
        try
        {
            return Aead.SealFrame(accountKey, context, secret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(accountKey);
        }
    }

    public byte[] Unwrap(string accountId, string context, byte[] wrapped)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wrapped);
        var accountKey = DeriveAccountMasterKey(accountId);
        try
        {
            return Aead.OpenFrame(accountKey, context, wrapped);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(accountKey);
        }
    }

    public byte[] LoadOrCreateRootKeyBytes()
    {
        lock (_gate)
        {
            if (_cachedRootKey is not null)
            {
                return (byte[])_cachedRootKey.Clone();
            }

            if (File.Exists(_keyFilePath))
            {
                return CacheExistingRootKeyLocked();
            }

            return CreateAndPersistRootKeyLocked();
        }
    }

    private byte[] CacheExistingRootKeyLocked()
    {
        var sealedBytes = File.ReadAllBytes(_keyFilePath);
        var plain = _unprotect(sealedBytes);
        if (plain.Length != RootKeyBytes)
        {
            CryptographicOperations.ZeroMemory(plain);
            throw new CryptographicException($"DPAPI master key '{_keyFilePath}' must unseal to {RootKeyBytes} bytes.");
        }

        _cachedRootKey = plain;
        return (byte[])_cachedRootKey.Clone();
    }

    private byte[] CreateAndPersistRootKeyLocked()
    {
        var created = RandomNumberGenerator.GetBytes(RootKeyBytes);
        var dir = Path.GetDirectoryName(_keyFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            _ = Directory.CreateDirectory(dir);
        }

        var sealedBytes = _protect(created);
        WriteAtomicNoReplace(_keyFilePath, sealedBytes);
        if (File.Exists(_keyFilePath))
        {
            CryptographicOperations.ZeroMemory(created);
            return CacheExistingRootKeyLocked();
        }

        _cachedRootKey = created;
        return (byte[])_cachedRootKey.Clone();
    }

    private byte[] DeriveAccountMasterKey(string accountId)
    {
        var root = LoadOrCreateRootKeyBytes();
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, root, RootKeyBytes, info: Encoding.UTF8.GetBytes($"master|{accountId}"));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(root);
        }
    }

    private static void WriteAtomicNoReplace(string targetPath, byte[] bytes)
    {
        var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) { options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite; }
        try
        {
            using (var stream = new FileStream(tempPath, options)) { stream.Write(bytes); stream.Flush(flushToDisk: true); }
            try { File.Move(tempPath, targetPath, overwrite: false); }
            catch (IOException) { if (!File.Exists(targetPath)) { throw; } }
        }
        finally { if (File.Exists(tempPath)) { File.Delete(tempPath); } }
    }

    private static string DefaultDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(localAppData)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "custody")
            : Path.Combine(localAppData, "IntoChat", "custody");
    }

    [SupportedOSPlatform("windows")]
    private static byte[] SealCurrentUserDpapi(byte[] plaintext)
        => ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] OpenCurrentUserDpapi(byte[] ciphertext)
        => ProtectedData.Unprotect(ciphertext, Entropy, DataProtectionScope.CurrentUser);
}
