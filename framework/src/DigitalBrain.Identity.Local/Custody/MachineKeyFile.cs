using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace DigitalBrain.Identity.Local.Custody;

public interface IMachineKeyProtector
{
    byte[] Protect(byte[] key);
    byte[] Unprotect(byte[] stored);
}

public static class MachineKeyProtectors
{
    public static IMachineKeyProtector ForCurrentPlatform()
        => OperatingSystem.IsWindows() ? new DpapiMachineKeyProtector() : new KeyFileMachineKeyProtector();
}

public sealed class KeyFileMachineKeyProtector : IMachineKeyProtector
{
    public byte[] Protect(byte[] key) { ArgumentNullException.ThrowIfNull(key); return [.. key]; }
    public byte[] Unprotect(byte[] stored) { ArgumentNullException.ThrowIfNull(stored); return [.. stored]; }
}

public sealed class DpapiMachineKeyProtector : IMachineKeyProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DigitalBrain.Runtime.Orleans/master.key");

    public byte[] Protect(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return OperatingSystem.IsWindows() ? Seal(key) : throw NotHere();
    }

    public byte[] Unprotect(byte[] stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return OperatingSystem.IsWindows() ? Open(stored, Entropy) : throw NotHere();
    }

    internal byte[]? TryUnprotect(byte[] stored)
    {
        try { return Unprotect(stored); }
        catch (CryptographicException) { return null; }
    }

    internal static byte[] UnprotectWithoutEntropy(byte[] stored) => OperatingSystem.IsWindows() ? Open(stored, null) : throw NotHere();
    internal static byte[] ProtectWithoutEntropy(byte[] text) => OperatingSystem.IsWindows() ? SealWithoutEntropy(text) : throw NotHere();
    private static PlatformNotSupportedException NotHere() => new("DPAPI is available on Windows only.");

    [SupportedOSPlatform("windows")]
    private static byte[] Seal(byte[] key) => ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] SealWithoutEntropy(byte[] text) => ProtectedData.Protect(text, null, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] Open(byte[] stored, byte[]? entropy) => ProtectedData.Unprotect(stored, entropy, DataProtectionScope.CurrentUser);
}

public static class MachineKeyFile
{
    public const string FileName = "master.key";
    public const int KeyLength = 32;

    public static string? Read(string keyFile, IMachineKeyProtector protector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
        ArgumentNullException.ThrowIfNull(protector);
        return TryReadBytes(keyFile) is { } bytes ? Decode(bytes, protector) : null;
    }

    public static string LoadOrMint(string keyFile, string stateDirectory, IMachineKeyProtector protector, Action? prepareFolder = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        if (Read(keyFile, protector) is { } existing) { return existing; }
        if (System.IO.Directory.Exists(stateDirectory) && System.IO.Directory.EnumerateFiles(stateDirectory, "*", SearchOption.AllDirectories).Any())
        {
            throw new InvalidOperationException($"{Path.GetFileName(keyFile)} is missing under {Path.GetDirectoryName(keyFile)} but {stateDirectory} holds data. Restore the key file or set the master key explicitly; a new key would not open existing state.");
        }
        PrepareFolder(keyFile, prepareFolder);
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyLength));
        return TryWriteNew(keyFile, key, protector) ? key : Read(keyFile, protector)!;
    }

    public static void Create(string keyFile, string key, IMachineKeyProtector protector, Action? prepareFolder = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(protector);
        if (File.Exists(keyFile)) { throw new InvalidOperationException($"A master key already exists at {keyFile}; it is never replaced."); }
        PrepareFolder(keyFile, prepareFolder);
        if (!TryWriteNew(keyFile, key, protector)) { throw new InvalidOperationException($"A master key already exists at {keyFile}; it is never replaced."); }
    }

    public static bool CopyNew(string sourceFile, string keyFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
        return !File.Exists(keyFile) && TryReadBytes(sourceFile) is { } bytes && AtomicKeyFile.WriteOwnerOnly(keyFile, bytes, applyWindowsAcl: false, useUnixLink: true);
    }

    private static byte[]? TryReadBytes(string path)
    {
        const int maxAttempts = 64;
        var spin = new SpinWait();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var buffer = new byte[checked((int)stream.Length)];
                stream.ReadExactly(buffer);
                return buffer;
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (IOException) when (OperatingSystem.IsWindows() && attempt < maxAttempts && File.Exists(path)) { spin.SpinOnce(); }
        }
    }

    private static string Decode(byte[] stored, IMachineKeyProtector protector)
    {
        if (stored.Length < KeyLength) { throw new CryptographicException($"The master key file holds {stored.Length} bytes, fewer than a key; it is incomplete or damaged."); }
        if (protector is DpapiMachineKeyProtector dpapi)
        {
            return dpapi.TryUnprotect(stored) is { } raw ? AsKey(raw) : Encoding.UTF8.GetString(DpapiMachineKeyProtector.UnprotectWithoutEntropy(stored));
        }
        return AsKey(protector.Unprotect(stored), trim: true);
    }

    private static string AsKey(byte[] opened, bool trim = false)
    {
        if (opened.Length == KeyLength) { return Convert.ToBase64String(opened); }
        var text = Encoding.UTF8.GetString(opened);
        return trim ? text.Trim() : text;
    }

    private static void PrepareFolder(string keyFile, Action? prepareFolder)
    {
        if (prepareFolder is not null) { prepareFolder(); }
        else { System.IO.Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(keyFile))!); }
    }

    private static bool TryWriteNew(string keyFile, string key, IMachineKeyProtector protector)
    {
        var content = Seal(key, protector);
        if (Decode(content, protector) != key) { throw new CryptographicException("The sealed master key would not open to the same key; nothing was written."); }
        return AtomicKeyFile.WriteOwnerOnly(keyFile, content, applyWindowsAcl: false, useUnixLink: true);
    }

    private static byte[] Seal(string key, IMachineKeyProtector protector)
    {
        if (IsMintedKey(key, out var raw)) { return protector.Protect(raw); }
        var text = Encoding.UTF8.GetBytes(key);
        return protector is DpapiMachineKeyProtector ? DpapiMachineKeyProtector.ProtectWithoutEntropy(text) : protector.Protect(text);
    }

    private static bool IsMintedKey(string key, out byte[] raw)
    {
        try { raw = Convert.FromBase64String(key); }
        catch (FormatException) { raw = []; }
        return raw.Length == KeyLength && Convert.ToBase64String(raw) == key;
    }
}

internal static partial class AtomicKeyFile
{
    public static bool WriteOwnerOnly(string keyFile, byte[] content, bool applyWindowsAcl, bool useUnixLink)
    {
        var temp = keyFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) { options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite; }
        try
        {
            using (var stream = new FileStream(temp, options))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
            ApplyPermissions(temp, applyWindowsAcl);
            return OperatingSystem.IsWindows() || !useUnixLink ? MoveNoReplace(temp, keyFile) : LinkNoReplace(temp, keyFile);
        }
        finally
        {
            if (File.Exists(temp)) { File.Delete(temp); }
        }
    }

    private static void ApplyPermissions(string temp, bool applyWindowsAcl)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!applyWindowsAcl) { return; }
            var user = WindowsIdentity.GetCurrent().User;
            if (user is null) { return; }
            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(temp).SetAccessControl(security);
            return;
        }
        if (applyWindowsAcl) { File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
    }

    private static bool MoveNoReplace(string temp, string keyFile)
    {
        try { File.Move(temp, keyFile, overwrite: false); return true; }
        catch (IOException) when (File.Exists(keyFile)) { return false; }
    }

    private static bool LinkNoReplace(string temp, string keyFile)
    {
        if (Libc.Link(temp, keyFile) == 0) { return true; }
        if (Marshal.GetLastPInvokeError() == Libc.EExist) { return false; }
        try { File.Copy(temp, keyFile, overwrite: false); return true; }
        catch (IOException) when (File.Exists(keyFile)) { return false; }
    }

    private static partial class Libc
    {
        public const int EExist = 17;

        [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int Link(string existing, string created);
    }
}
