using IntoChat.OS.Modules.Infrastructure.Workspace;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

internal static class BinaryInspectionHelper
{
    private const int ProbeBytes = 4096;

    public static WorkspaceFileReadResult? TryInspectBinaryHeader(
        string path,
        long byteCount,
        string? requestedEncoding = null)
    {
        if (byteCount == 0) { return null; }
        Span<byte> buffer = stackalloc byte[ProbeBytes];
        int read;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            read = stream.Read(buffer);
        }
        if (read == 0) { return null; }
        var header = buffer[..read];
        if (DetectMagic(header) is { } magic) { return BuildBinaryResult(path, byteCount, magic); }
        if (HasTextByteOrderMark(header) || IsMultiByteUnicodeEncoding(requestedEncoding)) { return null; }
        return ContainsBinaryNull(header)
            ? BuildBinaryResult(path, byteCount, "Binary data (NUL byte detected in header)")
            : null;
    }

    private static WorkspaceFileReadResult BuildBinaryResult(string path, long byteCount, string summary)
    {
        var guidance = BuildGuidance(path, summary);
        return new WorkspaceFileReadResult(
            path,
            IsBinary: true,
            ByteCount: byteCount,
            HeaderSummary: summary,
            Guidance: guidance,
            Content: $"{summary} ({byteCount:N0} bytes). {guidance}",
            TotalLines: 0,
            StartLine: 0,
            ReturnedLines: 0,
            Truncated: false);
    }

    private static bool HasTextByteOrderMark(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 4
            && ((header[0] == 0xFF && header[1] == 0xFE && header[2] == 0x00 && header[3] == 0x00)
                || (header[0] == 0x00 && header[1] == 0x00 && header[2] == 0xFE && header[3] == 0xFF)))
        {
            return true;
        }

        if (header.Length >= 3 && header[0] == 0xEF && header[1] == 0xBB && header[2] == 0xBF)
        {
            return true;
        }

        return header.Length >= 2
            && ((header[0] == 0xFF && header[1] == 0xFE)
                || (header[0] == 0xFE && header[1] == 0xFF));
    }

    private static bool IsMultiByteUnicodeEncoding(string? encodingName)
    {
        if (string.IsNullOrWhiteSpace(encodingName))
        {
            return false;
        }

        var normalized = encodingName.Trim().ToLowerInvariant();
        return normalized is "utf-16" or "utf16" or "utf-16le" or "utf-16be" or "unicode" or "utf-32" or "utf32" or "utf-32le" or "utf-32be";
    }

    private static string? DetectMagic(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 2 && header[0] == 0x4D && header[1] == 0x5A)
        {
            return "Windows PE/COFF binary (MZ header)";
        }

        if (header.Length >= 4 && header[0] == 0x7F && header[1] == 0x45 && header[2] == 0x4C && header[3] == 0x46)
        {
            return "ELF executable/shared library";
        }

        if (header.Length >= 4 && ((header[0] == 0xCF && header[1] == 0xFA && header[2] == 0xED && header[3] == 0xFE)
            || (header[0] == 0xFE && header[1] == 0xED && header[2] == 0xFA && header[3] == 0xCF)
            || (header[0] == 0xCA && header[1] == 0xFE && header[2] == 0xBA && header[3] == 0xBE)))
        {
            return "Mach-O binary";
        }

        if (header.Length >= 4 && header[0] == 0x50 && header[1] == 0x4B && header[2] == 0x03 && header[3] == 0x04)
        {
            return "ZIP/archive container";
        }

        return null;
    }

    private static bool ContainsBinaryNull(ReadOnlySpan<byte> header)
        => header.IndexOf((byte)0) >= 0;

    private static string BuildGuidance(string path, string summary)
    {
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase)
            || summary.StartsWith("Windows PE", StringComparison.Ordinal))
        {
            return $"Refusing raw binary dump. Inspect '{Path.GetFileName(path)}' with os_shell using Airesoft.DisAsm, ilspycmd, or dumpbin.";
        }

        return $"Refusing raw binary dump. Inspect '{Path.GetFileName(path)}' with an appropriate CLI tool via os_shell.";
    }
}
