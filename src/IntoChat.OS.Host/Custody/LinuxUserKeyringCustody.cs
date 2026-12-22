using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Cryptography;
using IntoChat.OS.Host.Custody;

namespace IntoChat.OS.Host.Custody;

public sealed class LinuxUserKeyringCustody : IHostMasterKeyCustody
{
    public const string KeyFileName = "keyring.key";
    public const int RootKeyBytes = 32;

    private readonly string _keyFilePath;
    private readonly Lock _gate = new();
    private byte[]? _cachedRootKey;

    public LinuxUserKeyringCustody(string? directory = null)
    {
        var resolvedDir = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory() : Path.GetFullPath(directory);
        _keyFilePath = Path.Combine(resolvedDir, KeyFileName);
    }

    public MasterKeyCustodyKind Kind => MasterKeyCustodyKind.Configured;

    public string KeyFilePath => _keyFilePath;

    public static bool IsAvailable() => OperatingSystem.IsLinux();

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
        EnforceOwnerOnlyPermissions(_keyFilePath);
        var bytes = File.ReadAllBytes(_keyFilePath);
        if (bytes.Length != RootKeyBytes)
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw new CryptographicException($"User keyring key '{_keyFilePath}' must be {RootKeyBytes} bytes, found {bytes.Length}.");
        }

        _cachedRootKey = bytes;
        return (byte[])_cachedRootKey.Clone();
    }

    private byte[] CreateAndPersistRootKeyLocked()
    {
        EnsureOwnerDirectory(Path.GetDirectoryName(_keyFilePath)!);
        var created = RandomNumberGenerator.GetBytes(RootKeyBytes);
        WriteAtomicOwnerOnly(_keyFilePath, created);
        CryptographicOperations.ZeroMemory(created);
        return CacheExistingRootKeyLocked();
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

    private static void EnsureOwnerDirectory(string directory)
        => _ = OperatingSystem.IsWindows()
            ? System.IO.Directory.CreateDirectory(directory)
            : System.IO.Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    private static void EnforceOwnerOnlyPermissions(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var mode = File.GetUnixFileMode(path);
        const UnixFileMode disallowed = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        if ((mode & disallowed) != 0)
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static void WriteAtomicOwnerOnly(string targetPath, byte[] bytes)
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
        var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdgData))
        {
            return Path.Combine(xdgData, "intochat", "custody");
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "share", "intochat", "custody");
    }
}
