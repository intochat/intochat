using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Identity.Local.Custody;

/// <summary>
/// The one reader and writer of a machine master-key file. A key is a string; a minted key's file holds its 32 bytes sealed by an
/// <see cref="IMachineKeyProtector"/>. An existing file is never replaced: a new file is written next to it, checked, and moved in only
/// where none exists.
/// </summary>
/// <remarks>
/// It also reads the earlier text format, the key's UTF-8 text sealed by DPAPI without entropy (or stored as is where there is no
/// DPAPI), and returns that text exactly, because the text is what derives every brain key. A restored key that is not the base64 text of
/// 32 bytes is written back in that format.
/// </remarks>
public static partial class MachineKeyFile
{
    /// <summary>The key file name under <c>&lt;Home&gt;/secrets</c>.</summary>
    public const string FileName = "master.key";

    /// <summary>The bytes of a minted key.</summary>
    public const int KeyLength = 32;

    /// <summary>The key in <paramref name="keyFile"/>; null when there is no file.</summary>
    /// <exception cref="CryptographicException">The file cannot be opened by this user on this machine, or is shorter than a minted key.</exception>
    public static string? Read(string keyFile, IMachineKeyProtector protector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
        ArgumentNullException.ThrowIfNull(protector);
        return TryReadBytes(keyFile) is { } bytes ? Decode(bytes, protector) : null;
    }

    /// <summary>Reads the key, minting one when there is no file. When two processes mint at once, both return the key that was written first.</summary>
    /// <param name="keyFile">The key file.</param>
    /// <param name="stateDirectory">The state the key opens; a mint is refused while it holds a file.</param>
    /// <param name="protector">Seals and opens the file.</param>
    /// <param name="prepareFolder">Creates the key file's folder owner-only before a mint; null creates it with default access.</param>
    /// <exception cref="InvalidOperationException">There is no key file while <paramref name="stateDirectory"/> holds data.</exception>
    public static string LoadOrMint(string keyFile, string stateDirectory, IMachineKeyProtector protector, Action? prepareFolder = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        if (Read(keyFile, protector) is { } existing) { return existing; }
        if (System.IO.Directory.Exists(stateDirectory) && System.IO.Directory.EnumerateFiles(stateDirectory, "*", SearchOption.AllDirectories).Any())
        {
            throw new InvalidOperationException(
                $"{Path.GetFileName(keyFile)} is missing under {Path.GetDirectoryName(keyFile)} but {stateDirectory} holds data. "
                + "Restore the key file or set the master key explicitly; a new key would not open existing state.");
        }
        PrepareFolder(keyFile, prepareFolder);
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyLength));
        return TryWriteNew(keyFile, key, protector) ? key : Read(keyFile, protector)!;
    }

    /// <summary>Writes <paramref name="key"/> where there is no key file, as when a backup is restored; it then reads back as exactly <paramref name="key"/>.</summary>
    /// <param name="keyFile">The key file.</param>
    /// <param name="key">Any key <see cref="Read"/> can return: the base64 text of a 32-byte key is sealed as its bytes, any other text in the earlier text format.</param>
    /// <param name="protector">Seals the file.</param>
    /// <param name="prepareFolder">Creates the key file's folder owner-only; null creates it with default access.</param>
    /// <exception cref="InvalidOperationException">A key file exists.</exception>
    /// <exception cref="CryptographicException">The sealed file would not read back as exactly <paramref name="key"/>; nothing was written.</exception>
    public static void Create(string keyFile, string key, IMachineKeyProtector protector, Action? prepareFolder = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(protector);
        if (File.Exists(keyFile)) { throw new InvalidOperationException($"A master key already exists at {keyFile}; it is never replaced."); }
        PrepareFolder(keyFile, prepareFolder);
        if (!TryWriteNew(keyFile, key, protector)) { throw new InvalidOperationException($"A master key already exists at {keyFile}; it is never replaced."); }
    }

    /// <summary>Copies <paramref name="sourceFile"/>'s bytes to <paramref name="keyFile"/> where no file exists, moving a complete copy in so no reader sees part of one.</summary>
    /// <returns>False when a file was already at <paramref name="keyFile"/>, which stays as it is.</returns>
    public static bool CopyNew(string sourceFile, string keyFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
        return !File.Exists(keyFile) && TryReadBytes(sourceFile) is { } bytes && TryMoveNew(keyFile, bytes);
    }

    private static byte[]? TryReadBytes(string path)
    {
        const int maxAttempts = 6;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var buffer = new byte[checked((int)stream.Length)];
                stream.ReadExactly(buffer);
                return buffer;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (IOException) when (OperatingSystem.IsWindows() && attempt < maxAttempts && File.Exists(path))
            {
                Thread.Sleep(attempt * 5);
            }
        }
    }

    private static string Decode(byte[] stored, IMachineKeyProtector protector)
    {
        // A minted key is 32 bytes, its DPAPI blob is longer, and every launcher wrote text keys as 44-character base64. A shorter file
        // is one caught mid-write by the exclusive-create fallback in LinkNoReplace, or truncated, and is refused rather than read as a key.
        if (stored.Length < KeyLength)
        {
            throw new CryptographicException($"The master key file holds {stored.Length} bytes, fewer than a key; it is incomplete or damaged.");
        }
        if (protector is DpapiMachineKeyProtector dpapi)
        {
            return dpapi.TryUnprotect(stored) is { } raw
                ? AsKey(raw)
                : Encoding.UTF8.GetString(DpapiMachineKeyProtector.UnprotectWithoutEntropy(stored));
        }
        // Without DPAPI the earlier text format is the key's text as is, so 32 bytes are taken as a minted key and anything else as text.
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

    // Seals the key, opens the sealed bytes again and compares, and only then moves the file in; false when another file got there first.
    private static bool TryWriteNew(string keyFile, string key, IMachineKeyProtector protector)
    {
        var content = Seal(key, protector);
        if (Decode(content, protector) != key) { throw new CryptographicException("The sealed master key would not open to the same key; nothing was written."); }
        return TryMoveNew(keyFile, content);
    }

    // The base64 text of a 32-byte key is sealed as its bytes; any other text keeps the earlier text format, so it opens to the same string.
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

    private static bool TryMoveNew(string keyFile, byte[] content)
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
            return OperatingSystem.IsWindows() ? MoveNoReplace(temp, keyFile) : LinkNoReplace(temp, keyFile);
        }
        finally
        {
            if (File.Exists(temp)) { File.Delete(temp); }
        }
    }

    // MoveFileEx without MOVEFILE_REPLACE_EXISTING fails atomically when the target exists.
    private static bool MoveNoReplace(string temp, string keyFile)
    {
        try
        {
            File.Move(temp, keyFile, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(keyFile))
        {
            return false;
        }
    }

    // On Unix File.Move(overwrite: false) checks the target and then calls rename(), which replaces a file another process moved in
    // between; link() fails atomically with EEXIST instead. A file system without hard links gets an exclusive create, which never
    // replaces a file either; a reader that catches that copy before its 32 bytes are in is refused by Decode.
    private static bool LinkNoReplace(string temp, string keyFile)
    {
        if (Libc.Link(temp, keyFile) == 0) { return true; }
        var errno = Marshal.GetLastPInvokeError();
        if (errno == Libc.EExist) { return false; }
        try
        {
            File.Copy(temp, keyFile, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(keyFile))
        {
            return false;
        }
    }

    private static partial class Libc
    {
        public const int EExist = 17; // The same on Linux and macOS.

        [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int Link(string existing, string created);
    }
}
