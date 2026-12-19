using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IntoChat.OS.Release.Distribution;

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

public static class SovereignRootfsStager
{
    public const long DefaultReproducibleEpoch = 1797033600L;

    public static void VerifyNvidiaGspFirmwareVersionLockstep(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var kernelManifestPath = Path.Combine(repoRoot, "eng", "os-image", "kernel", "nvidia-open.manifest.json");
        var fwAllowlistPath = Path.Combine(repoRoot, "eng", "os-image", "firmware", "firmware-allowlist.json");
        if (!File.Exists(kernelManifestPath) || !File.Exists(fwAllowlistPath))
        {
            throw new FileNotFoundException("Missing nvidia-open.manifest.json or firmware-allowlist.json.");
        }

        var kernelVer = JsonSerializer.Deserialize(File.ReadAllText(kernelManifestPath), ReleaseJsonContext.Default.NvidiaOpenManifest)?.NvidiaOpen?.Version
            ?? throw new InvalidOperationException("nvidiaOpen.version missing in nvidia-open.manifest.json.");
        var fwDoc = JsonSerializer.Deserialize(File.ReadAllText(fwAllowlistPath), ReleaseJsonContext.Default.FirmwareAllowlistDocument);
        var fwVer = fwDoc?.NvidiaOpenExpectedVersion
            ?? throw new InvalidOperationException("nvidiaOpenExpectedVersion missing in firmware-allowlist.json.");

        if (!string.Equals(kernelVer, fwVer, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"NVIDIA GSP firmware version lockstep mismatch: nvidia-open kernel module is '{kernelVer}' while firmware-allowlist expects '{fwVer}'.");
        }

        var gsp = fwDoc.NvidiaGsp ?? [];
        if (!gsp.Any(p => p.Contains(kernelVer, StringComparison.Ordinal) && p.Contains("gsp_ga10x.bin", StringComparison.Ordinal))
            || !gsp.Any(p => p.Contains(kernelVer, StringComparison.Ordinal) && p.Contains("gsp_tu10x.bin", StringComparison.Ordinal)))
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
        PopulateRootfsTree(repoRoot, stagingDir, nativeAotKernelBinary, sandboxApphostBinary, drmShellBinary);
        NormalizeTimestamps(stagingDir, sourceDateEpoch);
        RootfsForbiddenBinaryScanner.AssertCleanOrThrow(stagingDir);

        var erofsBytes = BuildDeterministicErofsArchive(stagingDir, sourceDateEpoch);
        return new StagedSovereignRootfs(
            stagingDir,
            erofsBytes,
            Convert.ToHexStringLower(SHA256.HashData(erofsBytes)),
            ComputeDeterministicDmVerityRootHash(erofsBytes),
            sourceDateEpoch);
    }

    public static byte[] BuildDeterministicErofsArchive(string rootfsDir, long sourceDateEpoch = DefaultReproducibleEpoch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootfsDir);
        var fullRoot = Path.GetFullPath(rootfsDir);
        var files = Directory.GetFiles(fullRoot, "*", SearchOption.AllDirectories)
            .Select(f => (FullPath: f, RelPath: Path.GetRelativePath(fullRoot, f).Replace('\\', '/')))
            .OrderBy(static x => x.RelPath, StringComparer.Ordinal)
            .ToArray();

        using var ms = new MemoryStream();
        var header = new byte[4096];
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(1024, 4), 0xE0F5E1E2U);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(1032, 8), sourceDateEpoch);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1040, 4), files.Length);
        ms.Write(header);

        foreach (var (fullPath, relPath) in files) { WriteErofsInode(ms, fullPath, relPath, sourceDateEpoch); }
        var blockRem = (int)(ms.Position % 4096);
        if (blockRem != 0) { ms.Write(new byte[4096 - blockRem]); }
        return ms.ToArray();
    }

    internal static string ComputeDeterministicDmVerityRootHash(ReadOnlySpan<byte> erofsPartitionBytes)
    {
        const int blockSize = 4096;
        if (erofsPartitionBytes.IsEmpty) { return Convert.ToHexStringLower(SHA256.HashData([])); }

        var leafCount = (erofsPartitionBytes.Length + blockSize - 1) / blockSize;
        var currentLevel = new List<byte[]>(leafCount);
        var paddedBlock = new byte[blockSize];
        for (var i = 0; i < leafCount; i++)
        {
            var offset = i * blockSize;
            Array.Clear(paddedBlock);
            erofsPartitionBytes.Slice(offset, Math.Min(blockSize, erofsPartitionBytes.Length - offset)).CopyTo(paddedBlock);
            currentLevel.Add(SHA256.HashData(paddedBlock));
        }

        while (currentLevel.Count > 1) { currentLevel = ReduceVerityLevel(currentLevel, paddedBlock); }
        return Convert.ToHexStringLower(currentLevel[0]);
    }

    private static List<byte[]> ReduceVerityLevel(List<byte[]> currentLevel, byte[] paddedBlock)
    {
        var nextLevel = new List<byte[]>((currentLevel.Count + 127) / 128);
        for (var i = 0; i < currentLevel.Count; i += 128)
        {
            Array.Clear(paddedBlock);
            var take = Math.Min(128, currentLevel.Count - i);
            for (var j = 0; j < take; j++) { currentLevel[i + j].CopyTo(paddedBlock, j * 32); }
            nextLevel.Add(SHA256.HashData(paddedBlock));
        }

        return nextLevel;
    }

    private static void PopulateRootfsTree(string repoRoot, string stagingDir, byte[] kernel, byte[] sandbox, byte[] drm)
    {
        if (Directory.Exists(stagingDir)) { Directory.Delete(stagingDir, recursive: true); }
        Directory.CreateDirectory(Path.Combine(stagingDir, "sbin"));
        Directory.CreateDirectory(Path.Combine(stagingDir, "usr", "lib", "intochat", "unithost"));
        Directory.CreateDirectory(Path.Combine(stagingDir, "usr", "lib", "intochat", "shell"));
        Directory.CreateDirectory(Path.Combine(stagingDir, "etc"));
        Directory.CreateDirectory(Path.Combine(stagingDir, "var", "lib", "intochat"));

        File.WriteAllBytes(Path.Combine(stagingDir, "usr", "lib", "intochat", "IntoChat.OS.Kernel"), kernel);
        File.WriteAllBytes(Path.Combine(stagingDir, "sbin", "init"), kernel);
        File.WriteAllBytes(Path.Combine(stagingDir, "usr", "lib", "intochat", "unithost", "IntoChat.OS.Sandbox"), sandbox);
        File.WriteAllBytes(Path.Combine(stagingDir, "usr", "lib", "intochat", "shell", "intochat_drm_shell"), drm);
        var osReleaseSrc = Path.Combine(repoRoot, "eng", "os-image", "systemd-boot", "os-release");
        if (File.Exists(osReleaseSrc)) { File.Copy(osReleaseSrc, Path.Combine(stagingDir, "etc", "os-release"), overwrite: true); }
    }

    private static void NormalizeTimestamps(string stagingDir, long sourceDateEpoch)
    {
        var fixedUtc = DateTimeOffset.FromUnixTimeSeconds(sourceDateEpoch).UtcDateTime;
        foreach (var file in Directory.EnumerateFiles(stagingDir, "*", SearchOption.AllDirectories)) { File.SetLastWriteTimeUtc(file, fixedUtc); }
        foreach (var dir in Directory.EnumerateDirectories(stagingDir, "*", SearchOption.AllDirectories)) { Directory.SetLastWriteTimeUtc(dir, fixedUtc); }
    }

    private static void WriteErofsInode(MemoryStream ms, string fullPath, string relPath, long sourceDateEpoch)
    {
        Span<byte> entryHdr = stackalloc byte[16];
        var pathBytes = Encoding.UTF8.GetBytes(relPath);
        var content = File.ReadAllBytes(fullPath);
        BinaryPrimitives.WriteInt32LittleEndian(entryHdr[..4], pathBytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(entryHdr.Slice(4, 4), content.Length);
        BinaryPrimitives.WriteInt64LittleEndian(entryHdr.Slice(8, 8), sourceDateEpoch);
        ms.Write(entryHdr);
        ms.Write(pathBytes);
        ms.Write(content);
        var rem = (int)(ms.Position % 64);
        if (rem != 0) { ms.Write(new byte[64 - rem]); }
    }
}
