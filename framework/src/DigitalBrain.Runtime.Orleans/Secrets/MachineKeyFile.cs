using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Runtime.Orleans;

/// <summary>
/// The one reader and writer of a machine master-key file. A key is a string; the file holds its 32 bytes sealed by an
/// <see cref="IMachineKeyProtector"/>. An existing file is never replaced: a new file is written next to it, checked, and moved in only
/// where none exists.
/// </summary>
/// <remarks>
/// It also reads the earlier text format, the key's UTF-8 text sealed by DPAPI without entropy (or stored as is where there is no
/// DPAPI), and returns that text exactly, because the text is what derives every brain key.
/// </remarks>
public static class MachineKeyFile
{
    /// <summary>The key file name under <c>&lt;Home&gt;/secrets</c>.</summary>
    public const string FileName = "master.key";

    /// <summary>The bytes of a minted key.</summary>
    public const int KeyLength = 32;

    /// <summary>The key in <paramref name="keyFile"/>; null when there is no file.</summary>
    /// <exception cref="CryptographicException">The file cannot be opened by this user on this machine.</exception>
    public static string? Read(string keyFile, IMachineKeyProtector protector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
        ArgumentNullException.ThrowIfNull(protector);
        return File.Exists(keyFile) ? Decode(File.ReadAllBytes(keyFile), protector) : null;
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
        if (Directory.Exists(stateDirectory) && Directory.EnumerateFiles(stateDirectory, "*", SearchOption.AllDirectories).Any())
        {
            throw new InvalidOperationException(
                $"{Path.GetFileName(keyFile)} is missing under {Path.GetDirectoryName(keyFile)} but {stateDirectory} holds data. "
                + "Restore the key file or set the master key explicitly; a new key would not open existing state.");
        }
        PrepareFolder(keyFile, prepareFolder);
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyLength));
        return TryWriteNew(keyFile, key, protector) ? key : Read(keyFile, protector)!;
    }

    /// <summary>Writes <paramref name="key"/> where there is no key file, as when a backup is restored.</summary>
    /// <param name="keyFile">The key file.</param>
    /// <param name="key">The base64 text of a 32-byte key.</param>
    /// <param name="protector">Seals the file.</param>
    /// <param name="prepareFolder">Creates the key file's folder owner-only; null creates it with default access.</param>
    /// <exception cref="InvalidOperationException">A key file exists, or <paramref name="key"/> is not the base64 text of a 32-byte key.</exception>
    public static void Create(string keyFile, string key, IMachineKeyProtector protector, Action? prepareFolder = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
        ArgumentNullException.ThrowIfNull(protector);
        if (File.Exists(keyFile)) { throw new InvalidOperationException($"A master key already exists at {keyFile}; it is never replaced."); }
        PrepareFolder(keyFile, prepareFolder);
        if (!TryWriteNew(keyFile, key, protector)) { throw new InvalidOperationException($"A master key already exists at {keyFile}; it is never replaced."); }
    }

    private static string Decode(byte[] stored, IMachineKeyProtector protector)
    {
        if (protector is DpapiMachineKeyProtector dpapi)
        {
            return dpapi.TryUnprotect(stored) is { } raw
                ? Convert.ToBase64String(raw)
                : Encoding.UTF8.GetString(DpapiMachineKeyProtector.UnprotectWithoutEntropy(stored));
        }
        var opened = protector.Unprotect(stored);
        return opened.Length == KeyLength ? Convert.ToBase64String(opened) : Encoding.UTF8.GetString(opened).Trim();
    }

    private static void PrepareFolder(string keyFile, Action? prepareFolder)
    {
        if (prepareFolder is not null) { prepareFolder(); }
        else { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(keyFile))!); }
    }

    // Seals the key, opens the sealed bytes again and compares, and only then moves the file in; false when another file got there first.
    private static bool TryWriteNew(string keyFile, string key, IMachineKeyProtector protector)
    {
        byte[] raw;
        try { raw = Convert.FromBase64String(key); }
        catch (FormatException) { raw = []; }
        if (raw.Length != KeyLength || Convert.ToBase64String(raw) != key)
        {
            throw new InvalidOperationException($"A master key file holds the base64 text of a {KeyLength}-byte key; this key is not one.");
        }
        var content = protector.Protect(raw);
        if (Decode(content, protector) != key) { throw new CryptographicException("The sealed master key did not open to the same key; nothing was written."); }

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
        finally
        {
            if (File.Exists(temp)) { File.Delete(temp); }
        }
    }
}
