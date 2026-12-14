using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Identity.Local.Custody;

/// <summary>Seals the key with DPAPI for the current Windows user.</summary>
public sealed class DpapiMachineKeyProtector : IMachineKeyProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DigitalBrain.Runtime.Orleans/master.key");

    /// <inheritdoc />
    public byte[] Protect(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return OperatingSystem.IsWindows() ? Seal(key) : throw NotHere();
    }

    /// <inheritdoc />
    public byte[] Unprotect(byte[] stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return OperatingSystem.IsWindows() ? Open(stored, Entropy) : throw NotHere();
    }

    // Null when the bytes were not sealed with this protector's entropy (or not by this user).
    internal byte[]? TryUnprotect(byte[] stored)
    {
        try { return Unprotect(stored); }
        catch (CryptographicException) { return null; }
    }

    // The earlier text format of MachineKeyFile: sealed for the same user with no entropy.
    internal static byte[] UnprotectWithoutEntropy(byte[] stored)
        => OperatingSystem.IsWindows() ? Open(stored, null) : throw NotHere();

    // Writes that earlier text format, for a restored key that is not the base64 text of 32 bytes.
    internal static byte[] ProtectWithoutEntropy(byte[] text)
        => OperatingSystem.IsWindows() ? SealWithoutEntropy(text) : throw NotHere();

    private static PlatformNotSupportedException NotHere() => new("DPAPI is available on Windows only.");

    [SupportedOSPlatform("windows")]
    private static byte[] Seal(byte[] key) => ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] SealWithoutEntropy(byte[] text) => ProtectedData.Protect(text, null, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] Open(byte[] stored, byte[]? entropy) => ProtectedData.Unprotect(stored, entropy, DataProtectionScope.CurrentUser);
}
