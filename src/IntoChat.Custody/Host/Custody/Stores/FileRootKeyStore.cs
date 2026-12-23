using System.Security.Cryptography;

namespace IntoChat.Host.Custody;

public sealed class FileRootKeyStore : IRootKeyStore
{
    public const string DefaultFileName = "master-key";
    public const int RootKeyBytes = 32;

    private readonly Lock _gate = new();
    private readonly string _directory;
    private readonly string _keyFile;
    private byte[]? _cached;

    public FileRootKeyStore(string? directory = null, string fileName = DefaultFileName)
    {
        _directory = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory() : Path.GetFullPath(directory);
        _keyFile = Path.Combine(_directory, fileName);
    }

    public string KeyFilePath => _keyFile;

    public byte[] GetOrCreateRootKey()
    {
        lock (_gate)
        {
            if (_cached is not null)
            {
                return (byte[])_cached.Clone();
            }

            if (File.Exists(_keyFile))
            {
                _cached = ReadVerified(_keyFile);
                return (byte[])_cached.Clone();
            }

            EnsureOwnerDirectory(_directory);
            var created = RandomNumberGenerator.GetBytes(RootKeyBytes);
            _ = AtomicKeyFile.WriteOwnerOnly(_keyFile, created, applyWindowsAcl: true, useUnixLink: false);
            _cached = ReadVerified(_keyFile);
            return (byte[])_cached.Clone();
        }
    }

    private static byte[] ReadVerified(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length != RootKeyBytes)
        {
            throw new CryptographicException($"The master key file '{path}' must be {RootKeyBytes} bytes, found {bytes.Length}.");
        }

        return bytes;
    }

    private static void EnsureOwnerDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateDirectory(directory);
        }
        else
        {
            System.IO.Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    internal static string DefaultDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(localAppData)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "custody")
            : Path.Combine(localAppData, "IntoChat", "custody");
    }
}
