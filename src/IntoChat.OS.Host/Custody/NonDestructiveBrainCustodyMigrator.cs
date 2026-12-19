using System.Security.Cryptography;
using DigitalBrain.Identity.Local.Custody;

namespace IntoChat.OS.Host.Custody;

public static class NonDestructiveBrainCustodyMigrator
{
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

        return RewrapAndVerifyRoundTrip(source, target, accountId, context, wrapped);
    }

    private static byte[] RewrapAndVerifyRoundTrip(
        IMasterKeyCustody source,
        IMasterKeyCustody target,
        string accountId,
        string context,
        byte[] wrapped)
    {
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
            ZeroIfAllocated(plainSecret);
            ZeroIfAllocated(verifiedSecret);
        }
    }

    private static void ZeroIfAllocated(byte[]? buffer)
    {
        if (buffer is not null)
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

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
        var migratedBytes = RewrapEnvelope(source, target, accountId, context, File.ReadAllBytes(fullPath));
        WriteAtomically(fullPath, migratedBytes);
    }

    private static void WriteAtomically(string fullPath, byte[] bytes)
    {
        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.migrating.tmp";
        var succeeded = false;
        try
        {
            var options = CreateRestrictiveWriteOptions();
            using (var stream = new FileStream(tempPath, options))
            {
                stream.Write(bytes);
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

    private static FileStreamOptions CreateRestrictiveWriteOptions()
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

        return options;
    }
}
