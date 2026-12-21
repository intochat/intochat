using System.IO.Compression;
using DigitalBrain.Capabilities.Storage.Confinement;

namespace IntoChat.OS.Modules.Apps;

internal static class SafeZipBundleReader
{
    public const int DefaultMaxEntryCount = 2048;
    public const long DefaultMaxUncompressedBytes = 256L * 1024 * 1024;
    public const long DefaultMaxEntryBytes = 32L * 1024 * 1024;

    public static void ExtractToDirectory(
        string zipPath,
        string destinationDir,
        int maxEntryCount = DefaultMaxEntryCount,
        long maxUncompressedBytes = DefaultMaxUncompressedBytes,
        long maxEntryBytes = DefaultMaxEntryBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDir);
        using var archive = ZipFile.OpenRead(zipPath);
        ExtractToDirectory(archive, destinationDir, maxEntryCount, maxUncompressedBytes, maxEntryBytes, zipPath);
    }

    public static void ExtractToDirectory(
        ZipArchive archive,
        string destinationDir,
        int maxEntryCount = DefaultMaxEntryCount,
        long maxUncompressedBytes = DefaultMaxUncompressedBytes,
        long maxEntryBytes = DefaultMaxEntryBytes,
        string archiveLabel = "archive.zip")
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDir);
        ValidateBounds(archive, archiveLabel, maxEntryCount, maxUncompressedBytes, maxEntryBytes);
        var trustedRoot = PathConfinement.Normalize(destinationDir);
        foreach (var entry in archive.Entries)
        {
            if (!string.IsNullOrEmpty(entry.Name))
            {
                ExtractEntry(entry, trustedRoot, maxEntryBytes);
            }
        }
    }

    public static void ValidateBounds(
        ZipArchive archive,
        string archiveLabel,
        int maxEntryCount = DefaultMaxEntryCount,
        long maxUncompressedBytes = DefaultMaxUncompressedBytes,
        long maxEntryBytes = DefaultMaxEntryBytes)
    {
        ArgumentNullException.ThrowIfNull(archive);
        if (archive.Entries.Count > maxEntryCount)
        {
            throw new InvalidDataException($"Refusing zip archive '{archiveLabel}': {archive.Entries.Count} entries exceed the {maxEntryCount} entry limit.");
        }

        long declaredBytes = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.Length < 0 || entry.Length > maxEntryBytes)
            {
                throw new InvalidDataException($"Refusing zip entry '{entry.FullName}': size {entry.Length} exceeds {maxEntryBytes} bytes.");
            }
            if (entry.Length > maxUncompressedBytes - declaredBytes)
            {
                throw new InvalidDataException($"Refusing zip archive '{archiveLabel}': declared uncompressed size exceeds {maxUncompressedBytes} bytes.");
            }
            declaredBytes += entry.Length;
        }
    }

    public static string NormalizeRelativePath(string entryName)
    {
        var normalized = entryName.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Contains('\0', StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Refusing zip entry '{entryName}': invalid path.");
        }
        var segments = normalized.Split('/');
        foreach (var segment in segments)
        {
            if (segment is "." or ".." || segment.Contains(':', StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Refusing zip entry '{entryName}': path escapes destination.");
            }
        }
        return normalized;
    }

    public static async Task<byte[]> ReadEntryBytesAsync(
        ZipArchiveEntry entry,
        long maxEntryBytes = DefaultMaxEntryBytes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Length > maxEntryBytes)
        {
            throw new InvalidDataException($"Zip entry '{entry.FullName}' exceeds {maxEntryBytes} bytes.");
        }
        await using var stream = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxEntryBytes)
            {
                throw new InvalidDataException($"Zip entry '{entry.FullName}' uncompressed stream exceeds {maxEntryBytes} bytes.");
            }
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    private static void ExtractEntry(ZipArchiveEntry entry, string trustedRoot, long maxEntryBytes)
    {
        _ = NormalizeRelativePath(entry.FullName);
        string confined;
        try
        {
            confined = PathConfinement.ResolveUnder(trustedRoot, entry.FullName, refuseLinks: true);
        }
        catch (ConfinementDenied denied)
        {
            throw new InvalidDataException($"Refusing zip entry '{entry.FullName}': {denied.Reason}.", denied);
        }
        var relativeInside = confined.Substring(trustedRoot.Length + 1);
        var relativeDir = Path.GetDirectoryName(relativeInside);
        var targetDir = string.IsNullOrEmpty(relativeDir) ? trustedRoot : Path.Combine(trustedRoot, relativeDir);
        Directory.CreateDirectory(targetDir);
        using var src = entry.Open();
        using var dst = File.Create(Path.Combine(targetDir, Path.GetFileName(confined)));
        CopyBounded(src, dst, maxEntryBytes, entry.FullName);
    }

    private static void CopyBounded(Stream src, Stream dst, long maxBytes, string entryName)
    {
        var buffer = new byte[16384];
        long total = 0;
        int read;
        while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new InvalidDataException($"Zip entry '{entryName}' exceeds {maxBytes} bytes while extracting.");
            }
            dst.Write(buffer, 0, read);
        }
    }
}
