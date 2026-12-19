using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Cryptography;

namespace DigitalBrain.Identity.Local.Custody;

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
    PortableFido2 = 4,
    StrongBox = 5,
}

public sealed class ConfiguredMasterKeyCustody(byte[] root) : IMasterKeyCustody
{
    public byte[] Wrap(string accountId, string context, byte[] secret) => Aead.SealFrame(Master(accountId), context, secret);
    public byte[] Unwrap(string accountId, string context, byte[] wrapped) => Aead.OpenFrame(Master(accountId), context, wrapped);

    private byte[] Master(string accountId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, root, 32, info: Encoding.UTF8.GetBytes($"master|{accountId}"));
    }
}

public sealed class FileMasterKeyCustody : IMasterKeyCustody
{
    private const string FileName = "master-key";
    private const int KeyLength = 32;

    private readonly Lock _gate = new();
    private readonly string _directory;
    private readonly string _keyFile;
    private byte[]? _root;

    public FileMasterKeyCustody(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        _keyFile = Path.Combine(_directory, FileName);
    }

    public byte[] Wrap(string accountId, string context, byte[] secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        ArgumentNullException.ThrowIfNull(secret);
        return Aead.SealFrame(Master(accountId), context, secret);
    }

    public byte[] Unwrap(string accountId, string context, byte[] wrapped)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        ArgumentNullException.ThrowIfNull(wrapped);
        return Aead.OpenFrame(Master(accountId), context, wrapped);
    }

    private byte[] Master(string accountId)
        => HKDF.DeriveKey(HashAlgorithmName.SHA256, Root(), KeyLength, info: Encoding.UTF8.GetBytes($"master|{accountId}"));

    private byte[] Root()
    {
        lock (_gate)
        {
            if (_root is not null) { return _root; }
            if (File.Exists(_keyFile)) { return _root = ReadVerified(_keyFile); }
            EnsureOwnerDirectory(_directory);
            var created = RandomNumberGenerator.GetBytes(KeyLength);
            _ = AtomicKeyFile.WriteOwnerOnly(_keyFile, created, applyWindowsAcl: true, useUnixLink: false);
            return _root = ReadVerified(_keyFile);
        }
    }

    private static byte[] ReadVerified(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length != KeyLength)
        {
            throw new CryptographicException($"The master key file '{path}' must be {KeyLength} bytes, found {bytes.Length}.");
        }
        return bytes;
    }

    private static void EnsureOwnerDirectory(string directory)
    {
        if (OperatingSystem.IsWindows()) { System.IO.Directory.CreateDirectory(directory); }
        else { System.IO.Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }
}
