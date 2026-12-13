using System.Security.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody;

/// <summary>
/// Losslessly migrates wrapped key envelopes and Desktop master-key bundles from legacy Windows/macOS/Linux
/// Desktop custody (<see cref="ConfiguredMasterKeyCustody"/> / <see cref="FileMasterKeyCustody"/> / <see cref="WindowsCngTpmMasterKeyCustody"/>)
/// into Sovereign hardware custody (<see cref="Tpm2.LinuxTpm2MasterKeyCustody"/> or <see cref="Portable.PortableFido2Argon2Custody"/>)
/// without replacing inner per-brain data keys or wiping user state (<c>CLAUDE.md</c> line 18).
/// </summary>
public static class NonDestructiveBrainCustodyMigrator
{
    /// <summary>
    /// Unwraps <paramref name="wrapped"/> with <paramref name="source"/>, wraps the exact plaintext secret under <paramref name="target"/>,
    /// and verifies a full <see cref="IMasterKeyCustody.Unwrap"/> round-trip on <paramref name="target"/> matches byte-for-byte
    /// before returning the new ciphertext envelope.
    /// </summary>
    public static byte[] RewrapEnvelope(
        IMasterKeyCustody source,
        IMasterKeyCustody target,
        string accountId,
        string context,
        byte[] wrapped)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(wrapped);

        if (wrapped.Length == 0)
        {
            throw new CryptographicException("Cannot migrate an empty wrapped custody envelope.");
        }

        byte[]? plainSecret = null;
        byte[]? verifiedSecret = null;
        try
        {
            plainSecret = source.Unwrap(accountId, context, wrapped);
            var rewrapped = target.Wrap(accountId, context, plainSecret);
            verifiedSecret = target.Unwrap(accountId, context, rewrapped);

            if (!CryptographicOperations.FixedTimeEquals(plainSecret, verifiedSecret))
            {
                throw new CryptographicException("Target hardware custody round-trip verification failed; refusing to commit migrated envelope.");
            }

            return rewrapped;
        }
        finally
        {
            if (plainSecret is not null)
            {
                CryptographicOperations.ZeroMemory(plainSecret);
            }

            if (verifiedSecret is not null)
            {
                CryptographicOperations.ZeroMemory(verifiedSecret);
            }
        }
    }

    /// <summary>
    /// Crash-safe atomic file migration: verifies <see cref="RewrapEnvelope"/> in memory first, writes the verified target envelope
    /// to a unique <c>.tmp</c> sibling file with <c>flushToDisk: true</c> (<c>fsync</c>), and atomically swaps via <see cref="File.Move(string, string, bool)"/>.
    /// Power loss or decryption failure at any instruction leaves the original file 100% intact.
    /// </summary>
    public static void RewrapEnvelopeFileAtomically(
        string envelopeFilePath,
        IMasterKeyCustody source,
        IMasterKeyCustody target,
        string accountId,
        string context)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(envelopeFilePath);
        if (!File.Exists(envelopeFilePath))
        {
            throw new FileNotFoundException("Source custody envelope file does not exist.", envelopeFilePath);
        }

        var fullPath = Path.GetFullPath(envelopeFilePath);
        var existingBytes = File.ReadAllBytes(fullPath);
        var migratedBytes = RewrapEnvelope(source, target, accountId, context, existingBytes);

        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.migrating.tmp";
        var succeeded = false;
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(tempPath, options))
            {
                stream.Write(migratedBytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            succeeded = true;
        }
        finally
        {
            if (!succeeded && File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
