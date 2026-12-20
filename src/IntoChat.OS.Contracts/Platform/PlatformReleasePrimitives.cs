using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Contracts.Platform;

public readonly record struct Sha256Digest
{
    public const int HexLength = 64;

    public string Hex64 { get; }

    public Sha256Digest(string hex64)
    {
        if (!IsValidHex64(hex64))
        {
            throw new ArgumentException("Value must be a 64-character SHA-256 hex digest.", nameof(hex64));
        }

        Hex64 = hex64.ToLowerInvariant();
    }

    public static bool IsValidHex64(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length == HexLength
           && value.All(Uri.IsHexDigit);

    public static Sha256Digest Compute(ReadOnlySpan<byte> data)
        => new(Convert.ToHexStringLower(SHA256.HashData(data)));

    public override string ToString() => Hex64;
}

public readonly record struct SecurityEpoch(long Value) : IComparable<SecurityEpoch>
{
    public int CompareTo(SecurityEpoch other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

public static class DmVerityHashCalculator
{
    public const int BlockSize = 4096;

    public static string ComputeRootHash(ReadOnlySpan<byte> erofsPartitionBytes)
    {
        if (erofsPartitionBytes.IsEmpty)
        {
            return Convert.ToHexStringLower(SHA256.HashData([]));
        }

        var currentLevel = BuildLeafHashes(erofsPartitionBytes);
        while (currentLevel.Count > 1)
        {
            currentLevel = BuildParentLevel(currentLevel);
        }

        return Convert.ToHexStringLower(currentLevel[0]);
    }

    private static List<byte[]> BuildLeafHashes(ReadOnlySpan<byte> payload)
    {
        var leafCount = (payload.Length + BlockSize - 1) / BlockSize;
        var leaves = new List<byte[]>(leafCount);
        var paddedBlock = new byte[BlockSize];

        for (var i = 0; i < leafCount; i++)
        {
            var offset = i * BlockSize;
            var len = Math.Min(BlockSize, payload.Length - offset);
            Array.Clear(paddedBlock);
            payload.Slice(offset, len).CopyTo(paddedBlock);
            leaves.Add(SHA256.HashData(paddedBlock));
        }

        return leaves;
    }

    private static List<byte[]> BuildParentLevel(List<byte[]> children)
    {
        var paddedBlock = new byte[BlockSize];
        var nextLevel = new List<byte[]>((children.Count + 127) / 128);
        for (var i = 0; i < children.Count; i += 128)
        {
            Array.Clear(paddedBlock);
            var take = Math.Min(128, children.Count - i);
            for (var j = 0; j < take; j++)
            {
                children[i + j].CopyTo(paddedBlock, j * 32);
            }

            nextLevel.Add(SHA256.HashData(paddedBlock));
        }

        return nextLevel;
    }
}

public static class ZeroShellRootfsPolicy
{
    public static readonly IReadOnlySet<string> ForbiddenExecutables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "sh", "bash", "dash", "ash", "zsh", "ksh", "csh", "tcsh", "fish", "busybox", "toybox",
        "sshd", "ssh", "scp", "sftp", "nc", "netcat", "ncat", "socat", "telnet", "curl", "wget",
        "apt", "apt-get", "dpkg", "dnf", "yum", "rpm", "apk", "pacman", "zypper", "flatpak", "snap",
        "python", "python3", "perl", "ruby", "node", "nodejs", "php", "lua", "awk", "gawk", "mawk",
        "gcc", "g++", "clang", "clang++", "ld", "as", "make", "cmake", "gdb", "lldb", "strace", "ltrace",
        "sudo", "su", "passwd", "chsh",
        "adbd", "adb", "zygote", "zygote64", "dalvikvm", "dalvikvm64", "dex2oat", "app_process", "app_process64", "pm", "am",
    };

    public static readonly IReadOnlyList<string> ForbiddenScriptExtensions = [".sh", ".py", ".ps1"];

    public static string? InspectMemoryEntryViolation(string virtualPath, ReadOnlySpan<byte> content)
    {
        var normalized = virtualPath.Replace('\\', '/');
        var fileName = Path.GetFileName(normalized);
        var stem = fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(fileName)
            : fileName;

        if (ForbiddenExecutables.Contains(fileName) || ForbiddenExecutables.Contains(stem))
        {
            return $"{normalized}: forbidden binary '{fileName}'";
        }

        foreach (var ext in ForbiddenScriptExtensions)
        {
            if (normalized.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                return $"{normalized}: forbidden script extension '{ext}'";
            }
        }

        if (content.Length >= 2 && content[0] == (byte)'#' && content[1] == (byte)'!')
        {
            return $"{normalized}: forbidden '#!' shebang script";
        }

        return null;
    }

    public static IReadOnlyList<string> ScanDirectoryViolations(string rootfsDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootfsDir);
        if (!Directory.Exists(rootfsDir))
        {
            throw new DirectoryNotFoundException($"Rootfs staging directory '{rootfsDir}' does not exist.");
        }

        var violations = new List<string>();
        var fullRoot = Path.GetFullPath(rootfsDir);
        foreach (var entry in Directory.EnumerateFileSystemEntries(fullRoot, "*", SearchOption.AllDirectories))
        {
            ScanFileSystemEntry(fullRoot, entry, violations);
        }

        return violations;
    }

    private static void ScanFileSystemEntry(string fullRoot, string entry, List<string> violations)
    {
        var rel = Path.GetRelativePath(fullRoot, entry).Replace('\\', '/');
        var name = Path.GetFileName(entry);
        var stem = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(name) : name;
        if (ForbiddenExecutables.Contains(name) || ForbiddenExecutables.Contains(stem))
        {
            violations.Add($"{rel}: forbidden binary or symlink '{name}'");
            return;
        }

        var fsi = Directory.Exists(entry) ? (FileSystemInfo)new DirectoryInfo(entry) : new FileInfo(entry);
        if (fsi.LinkTarget is { Length: > 0 } target)
        {
            if (ForbiddenExecutables.Contains(Path.GetFileName(target.TrimEnd('/', '\\'))))
            {
                violations.Add($"{rel}: symlink points to forbidden target '{target}'");
            }

            return;
        }

        if (fsi is FileInfo fi && fi.Exists)
        {
            ScanRegularFile(entry, rel, fi, violations);
        }
    }

    private static void ScanRegularFile(string entry, string rel, FileInfo fi, List<string> violations)
    {
        foreach (var ext in ForbiddenScriptExtensions)
        {
            if (rel.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                violations.Add($"{rel}: forbidden script extension '{ext}'");
                return;
            }
        }

        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(entry);
            if ((mode & (UnixFileMode.SetUser | UnixFileMode.SetGroup)) != 0)
            {
                violations.Add($"{rel}: SUID/SGID bit set ({mode})");
            }
        }

        if (fi.Length >= 2)
        {
            Span<byte> magic = stackalloc byte[2];
            using var fs = new FileStream(entry, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Read(magic) == 2 && magic[0] == (byte)'#' && magic[1] == (byte)'!')
            {
                violations.Add($"{rel}: interpreter shebang ('#!') script is forbidden in zero-shell EROFS");
            }
        }
    }
}

public static class CanonicalReleaseSigningPayload
{
    public static byte[] BuildOsReleaseV1Bytes(
        string version,
        long securityEpoch,
        string architecture,
        string rootfsImageSha256,
        string dmVerityRootHash,
        string signedUkiSha256,
        long compressedBytes)
    {
        var payload = string.Create(
            CultureInfo.InvariantCulture,
            $"intochat-os-release-v1\nversion={version}\nepoch={securityEpoch}\narch={architecture}\nrootfs_sha256={rootfsImageSha256.ToLowerInvariant()}\nverity_root={dmVerityRootHash.ToLowerInvariant()}\nuki_sha256={signedUkiSha256.ToLowerInvariant()}\nbytes={compressedBytes}\n");
        return Encoding.UTF8.GetBytes(payload);
    }
}
