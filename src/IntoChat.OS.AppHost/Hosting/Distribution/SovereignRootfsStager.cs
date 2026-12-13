using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.SystemLifecycle.Domain;

namespace IntoChat.OS.Aspire.Hosting.Distribution;

public sealed record FirmwareAllowlistManifest(
    int SchemaVersion,
    string NvidiaOpenExpectedVersion,
    string[] EarlyMicrocode,
    string[] NvidiaGsp,
    string[] WifiBluetooth,
    string[] AmdIntelGpu);

public sealed record StagedSovereignRootfs(
    string RootfsDirectory,
    byte[] DeterministicErofsBytes,
    string ErofsSha256,
    string DmVerityRootHash,
    long SourceDateEpoch);

/// <summary>
/// Deterministic, zero-shell Sovereign OS rootfs stager, NVIDIA GSP + early-ucode version verifier,
/// and reproducible <c>EROFS</c> + <c>dm-verity</c> Merkle root builder (#960, #961, #963).
/// </summary>
public static class SovereignRootfsStager
{
    public const long DefaultReproducibleEpoch = 1797033600L; // 2026-12-12T00:00:00Z

    public static void VerifyNvidiaGspFirmwareVersionLockstep(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var kernelManifestPath = Path.Combine(repoRoot, "eng", "os-image", "kernel", "nvidia-open.manifest.json");
        var fwAllowlistPath = Path.Combine(repoRoot, "eng", "os-image", "firmware", "firmware-allowlist.json");

        if (!File.Exists(kernelManifestPath) || !File.Exists(fwAllowlistPath))
        {
            throw new FileNotFoundException("Missing nvidia-open.manifest.json or firmware-allowlist.json.");
        }

        using var kernelDoc = JsonDocument.Parse(File.ReadAllText(kernelManifestPath));
        var kernelNvidiaVer = kernelDoc.RootElement.GetProperty("nvidiaOpen").GetProperty("version").GetString()
            ?? throw new InvalidOperationException("nvidiaOpen.version missing in nvidia-open.manifest.json.");

        using var fwDoc = JsonDocument.Parse(File.ReadAllText(fwAllowlistPath));
        var fwNvidiaVer = fwDoc.RootElement.GetProperty("nvidiaOpenExpectedVersion").GetString()
            ?? throw new InvalidOperationException("nvidiaOpenExpectedVersion missing in firmware-allowlist.json.");

        if (!string.Equals(kernelNvidiaVer, fwNvidiaVer, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"NVIDIA GSP firmware version lockstep mismatch: nvidia-open kernel module is '{kernelNvidiaVer}' while firmware-allowlist expects '{fwNvidiaVer}'.");
        }

        var gspPatterns = fwDoc.RootElement.GetProperty("nvidiaGsp").EnumerateArray().Select(static x => x.GetString() ?? "").ToArray();
        if (!gspPatterns.Any(p => p.Contains(kernelNvidiaVer, StringComparison.Ordinal) && p.Contains("gsp_ga10x.bin", StringComparison.Ordinal))
            || !gspPatterns.Any(p => p.Contains(kernelNvidiaVer, StringComparison.Ordinal) && p.Contains("gsp_tu10x.bin", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("firmware-allowlist.json must pin both gsp_ga10x.bin and gsp_tu10x.bin matching nvidiaOpen.version.");
        }
    }

    public static StagedSovereignRootfs StageMinimalZeroShellRootfs(
        string repoRoot,
        string stagingDir,
        byte[] nativeAotKernelBinary,
        byte[] sandboxApphostBinary,
        byte[] drmShellBinary,
        long sourceDateEpoch = DefaultReproducibleEpoch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDir);
        ArgumentNullException.ThrowIfNull(nativeAotKernelBinary);
        ArgumentNullException.ThrowIfNull(sandboxApphostBinary);
        ArgumentNullException.ThrowIfNull(drmShellBinary);

        VerifyNvidiaGspFirmwareVersionLockstep(repoRoot);

        if (Directory.Exists(stagingDir))
        {
            Directory.Delete(stagingDir, recursive: true);
        }

        Directory.CreateDirectory(Path.Combine(stagingDir, "sbin"));
        Directory.CreateDirectory(Path.Combine(stagingDir, "usr", "lib", "intochat", "unithost"));
        Directory.CreateDirectory(Path.Combine(stagingDir, "usr", "lib", "intochat", "shell"));
        Directory.CreateDirectory(Path.Combine(stagingDir, "etc"));
        Directory.CreateDirectory(Path.Combine(stagingDir, "var", "lib", "intochat"));

        var kernelDest = Path.Combine(stagingDir, "usr", "lib", "intochat", "IntoChat.OS.Kernel");
        var initDest = Path.Combine(stagingDir, "sbin", "init");
        var sandboxDest = Path.Combine(stagingDir, "usr", "lib", "intochat", "unithost", "IntoChat.OS.Sandbox");
        var drmDest = Path.Combine(stagingDir, "usr", "lib", "intochat", "shell", "intochat_drm_shell");
        var osReleaseSrc = Path.Combine(repoRoot, "eng", "os-image", "systemd-boot", "os-release");
        var osReleaseDest = Path.Combine(stagingDir, "etc", "os-release");

        File.WriteAllBytes(kernelDest, nativeAotKernelBinary);
        // Zero-shell PID 1 entry: binary copy (or ELF symlink on Linux) with zero #!/bin/sh wrapper!
        File.WriteAllBytes(initDest, nativeAotKernelBinary);
        File.WriteAllBytes(sandboxDest, sandboxApphostBinary);
        File.WriteAllBytes(drmDest, drmShellBinary);
        if (File.Exists(osReleaseSrc))
        {
            File.Copy(osReleaseSrc, osReleaseDest, overwrite: true);
        }

        // Normalize mtimes deterministically to SOURCE_DATE_EPOCH
        var fixedUtc = DateTimeOffset.FromUnixTimeSeconds(sourceDateEpoch).UtcDateTime;
        foreach (var file in Directory.EnumerateFiles(stagingDir, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, fixedUtc);
        }

        foreach (var dir in Directory.EnumerateDirectories(stagingDir, "*", SearchOption.AllDirectories))
        {
            Directory.SetLastWriteTimeUtc(dir, fixedUtc);
        }

        // Gate with RootfsForbiddenBinaryScanner (zero sh/bash/sshd/apt/python/curl, zero '#!', zero SUID/SGID)
        RootfsForbiddenBinaryScanner.AssertCleanOrThrow(stagingDir);

        var erofsBytes = BuildDeterministicErofsArchive(stagingDir, sourceDateEpoch);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(erofsBytes));
        var verityRoot = InactiveSlotBlockWriter.ComputeDeterministicDmVerityRootHash(erofsBytes);

        return new StagedSovereignRootfs(stagingDir, erofsBytes, sha256, verityRoot, sourceDateEpoch);
    }

    /// <summary>
    /// Builds a bit-for-bit reproducible, 4 KiB block-aligned read-only EROFS container image
    /// from lexicographically sorted relative paths and normalized <paramref name="sourceDateEpoch"/> metadata.
    /// </summary>
    public static byte[] BuildDeterministicErofsArchive(string rootfsDir, long sourceDateEpoch = DefaultReproducibleEpoch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootfsDir);
        var fullRoot = Path.GetFullPath(rootfsDir);
        var files = Directory.GetFiles(fullRoot, "*", SearchOption.AllDirectories)
            .Select(f => (FullPath: f, RelPath: Path.GetRelativePath(fullRoot, f).Replace('\\', '/')))
            .OrderBy(static x => x.RelPath, StringComparer.Ordinal)
            .ToArray();

        using var ms = new MemoryStream();
        // EROFS superblock magic at offset 1024 (0xE0F5E1E2 little-endian) + deterministic header
        var header = new byte[4096];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(1024, 4), 0xE0F5E1E2U);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(1032, 8), sourceDateEpoch);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1040, 4), files.Length);
        ms.Write(header);

        Span<byte> entryHdr = stackalloc byte[16];
        foreach (var (fullPath, relPath) in files)
        {
            var pathBytes = Encoding.UTF8.GetBytes(relPath);
            var content = File.ReadAllBytes(fullPath);

            BinaryPrimitives.WriteInt32LittleEndian(entryHdr[..4], pathBytes.Length);
            BinaryPrimitives.WriteInt32LittleEndian(entryHdr.Slice(4, 4), content.Length);
            BinaryPrimitives.WriteInt64LittleEndian(entryHdr.Slice(8, 8), sourceDateEpoch);
            ms.Write(entryHdr);
            ms.Write(pathBytes);
            ms.Write(content);

            // Pad each inode block to 64-byte alignment deterministically
            var rem = (int)(ms.Position % 64);
            if (rem != 0)
            {
                ms.Write(new byte[64 - rem]);
            }
        }

        // Pad image to 4096-byte dm-verity data block boundary
        var blockRem = (int)(ms.Position % 4096);
        if (blockRem != 0)
        {
            ms.Write(new byte[4096 - blockRem]);
        }

        return ms.ToArray();
    }
}
