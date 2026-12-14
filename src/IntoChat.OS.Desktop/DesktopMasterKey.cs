using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Identity.Local.Custody;

// The launcher's master key. MachineKeyFile owns the file: its format, the one mint and the rule that an existing key is never replaced.
// On removable Portable USB drives (e.g. F:\IntoChat) or Amnesic (:amnesic:) boots, host-bound Windows DPAPI is NEVER used so the
// USB stick unlocks identically across any machine via passphrase-derived AEAD protection (or ephemeral RAM key in Amnesic mode).
internal static class DesktopMasterKey
{
    public const string PortablePassphraseEnvVar = "INTOCHAT_PORTABLE_PASSPHRASE";

    public static string LoadOrCreate(DesktopLayout layout, IMachineKeyProtector? protector = null, string? localAppDataPath = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (string.Equals(layout.HomeDirectory, ":amnesic:", StringComparison.OrdinalIgnoreCase)
            || string.Equals(layout.HomeDirectory, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        }

        var isRemovableUsb = DesktopBootstrap.IsPathOnRemovableDrive(layout.HomeDirectory);
        protector ??= isRemovableUsb
            ? CreatePortableProtector()
            : MachineKeyProtectors.ForCurrentPlatform();

        if (!isRemovableUsb)
        {
            _ = DesktopBootstrap.MigrateLegacyHome(layout, localAppDataPath);
            AdoptLegacyKeyFile(layout, protector);
        }

        return MachineKeyFile.LoadOrMint(layout.MasterKeyPath, layout.StateDirectory, protector, () => PrepareFolder(layout.MasterKeyPath));
    }

    public static IMachineKeyProtector CreatePortableProtector(string? passphraseOverride = null)
    {
        var passphrase = passphraseOverride ?? Environment.GetEnvironmentVariable(PortablePassphraseEnvVar);
        return !string.IsNullOrWhiteSpace(passphrase)
            ? new PortablePassphraseKeyProtector(passphrase)
            : new KeyFileMachineKeyProtector();
    }

    public static string? Read(string keyPath, IMachineKeyProtector? protector = null)
        => MachineKeyFile.Read(keyPath, protector ?? ResolveProtectorForPath(keyPath));

    public static void Restore(string keyPath, string key, IMachineKeyProtector? protector = null)
        => MachineKeyFile.Create(keyPath, key, protector ?? ResolveProtectorForPath(keyPath), () => PrepareFolder(keyPath));

    private static IMachineKeyProtector ResolveProtectorForPath(string keyPath)
        => DesktopBootstrap.IsPathOnRemovableDrive(keyPath)
            ? CreatePortableProtector()
            : MachineKeyProtectors.ForCurrentPlatform();

    // An older launcher kept the key in <Home>/master-key.dpapi. Once it opens, a complete copy of its bytes is moved in as master.key
    // where none exists; the old file stays as it is. Losing a race to another start leaves that start's file, which the load then reads.
    private static void AdoptLegacyKeyFile(DesktopLayout layout, IMachineKeyProtector protector)
    {
        if (File.Exists(layout.MasterKeyPath) || !File.Exists(layout.LegacyMasterKeyPath)) { return; }
        _ = MachineKeyFile.Read(layout.LegacyMasterKeyPath, protector);
        PrepareFolder(layout.MasterKeyPath);
        _ = MachineKeyFile.CopyNew(layout.LegacyMasterKeyPath, layout.MasterKeyPath);
    }

    private static void PrepareFolder(string keyPath)
    {
        var fullKeyPath = Path.GetFullPath(keyPath);
        if (File.Exists(fullKeyPath)) { return; }
        var folder = Path.GetDirectoryName(fullKeyPath)!;
        Directory.CreateDirectory(folder);
        if (File.Exists(fullKeyPath)) { return; }
        DesktopBootstrap.RestrictDirectoryToCurrentUser(folder);
    }

    /// <summary>
    /// Host-independent PBKDF2-SHA256 + AES-256-GCM protector for Portable USB <c>master.key</c> files,
    /// eliminating machine-bound Windows DPAPI lock-in on removable drives.
    /// </summary>
    internal sealed class PortablePassphraseKeyProtector(string passphrase) : IMachineKeyProtector
    {
        private static ReadOnlySpan<byte> Header => "ICPK"u8;

        public byte[] Protect(byte[] plaintext)
        {
            ArgumentNullException.ThrowIfNull(plaintext);
            var salt = RandomNumberGenerator.GetBytes(16);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, 210_000, HashAlgorithmName.SHA256, 32);
            try
            {
                var output = new byte[4 + 16 + 12 + 16 + plaintext.Length];
                Header.CopyTo(output.AsSpan(0, 4));
                salt.CopyTo(output.AsSpan(4, 16));
                nonce.CopyTo(output.AsSpan(20, 12));
                using var aes = new AesGcm(key, 16);
                aes.Encrypt(nonce, plaintext, output.AsSpan(48), output.AsSpan(32, 16), Header);
                return output;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        public byte[] Unprotect(byte[] protectedBytes)
        {
            ArgumentNullException.ThrowIfNull(protectedBytes);
            ReadOnlySpan<byte> span = protectedBytes;
            if (span.Length < 48 || !span[..4].SequenceEqual(Header))
            {
                throw new CryptographicException("Portable master key file does not have a valid ICPK header.");
            }

            var salt = span.Slice(4, 16).ToArray();
            var nonce = span.Slice(20, 12);
            var tag = span.Slice(32, 16);
            var cipher = span[48..];
            var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, 210_000, HashAlgorithmName.SHA256, 32);
            try
            {
                var plain = new byte[cipher.Length];
                using var aes = new AesGcm(key, 16);
                aes.Decrypt(nonce, cipher, tag, plain, Header);
                return plain;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
    }
}
