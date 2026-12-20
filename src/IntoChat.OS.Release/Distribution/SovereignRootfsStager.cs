using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Contracts.Platform;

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
        return OperatingSystem.IsLinux() && TryBuildWithNativeMkfsErofs(rootfsDir, sourceDateEpoch, out var realErofs)
            ? realErofs
            : BuildPortableDeterministicErofs(Path.GetFullPath(rootfsDir), sourceDateEpoch);
    }

    internal static string ComputeDeterministicDmVerityRootHash(ReadOnlySpan<byte> erofsPartitionBytes)
        => DmVerityHashCalculator.ComputeRootHash(erofsPartitionBytes);

    private static byte[] BuildPortableDeterministicErofs(string fullRoot, long sourceDateEpoch)
    {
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

    private static bool TryBuildWithNativeMkfsErofs(string rootfsDir, long sourceDateEpoch, out byte[] erofsBytes)
    {
        erofsBytes = [];
        if (!File.Exists("/usr/bin/mkfs.erofs")) { return false; }
        var tempImg = Path.Combine(Path.GetTempPath(), $"intochat-erofs-{Guid.NewGuid():N}.img");
        try
        {
            using var proc = Process.Start(CreateMkfsErofsStartInfo(rootfsDir, tempImg, sourceDateEpoch));
            if (proc is null || !proc.WaitForExit(15000) || proc.ExitCode != 0 || !File.Exists(tempImg)) { return false; }
            erofsBytes = File.ReadAllBytes(tempImg);
            return erofsBytes.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception) { return false; }
        finally { if (File.Exists(tempImg)) { File.Delete(tempImg); } }
    }

    private static ProcessStartInfo CreateMkfsErofsStartInfo(string rootfsDir, string tempImg, long sourceDateEpoch)
    {
        var psi = new ProcessStartInfo("/usr/bin/mkfs.erofs") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in (string[])["-U", "00000000-0000-0000-0000-000000000000", $"-T{sourceDateEpoch}", "--all-root", tempImg, Path.GetFullPath(rootfsDir)])
        {
            psi.ArgumentList.Add(arg);
        }

        return psi;
    }

    private static void PopulateRootfsTree(string repoRoot, string stagingDir, byte[] kernel, byte[] sandbox, byte[] drm)
    {
        if (Directory.Exists(stagingDir)) { Directory.Delete(stagingDir, recursive: true); }
        foreach (var rel in (string[])["sbin", "usr/lib/intochat/unithost", "usr/lib/intochat/shell", "usr/lib/intochat/repart.d", "etc", "var/lib/intochat"])
        {
            Directory.CreateDirectory(Path.Combine(stagingDir, rel));
        }

        File.WriteAllBytes(Path.Combine(stagingDir, "usr", "lib", "intochat", "IntoChat.OS.Kernel"), kernel);
        File.WriteAllBytes(Path.Combine(stagingDir, "sbin", "init"), kernel);
        File.WriteAllBytes(Path.Combine(stagingDir, "usr", "lib", "intochat", "unithost", "IntoChat.OS.Sandbox"), sandbox);
        File.WriteAllBytes(Path.Combine(stagingDir, "usr", "lib", "intochat", "shell", "intochat_drm_shell"), drm);
        var osReleaseSrc = Path.Combine(repoRoot, "eng", "os-image", "systemd-boot", "os-release");
        if (File.Exists(osReleaseSrc)) { File.Copy(osReleaseSrc, Path.Combine(stagingDir, "etc", "os-release"), overwrite: true); }
        CopyRepartDefinitions(repoRoot, Path.Combine(stagingDir, "usr", "lib", "intochat", "repart.d"));
    }

    private static void CopyRepartDefinitions(string repoRoot, string destRepartDir)
    {
        var srcDir = Path.Combine(repoRoot, "eng", "os-image", "repart.d");
        if (!Directory.Exists(srcDir)) { return; }
        foreach (var conf in Directory.GetFiles(srcDir, "*.conf").OrderBy(Path.GetFileName, StringComparer.Ordinal))
        {
            File.Copy(conf, Path.Combine(destRepartDir, Path.GetFileName(conf)), overwrite: true);
        }
    }

    private static void NormalizeTimestamps(string stagingDir, long sourceDateEpoch)
    {
        var fixedUtc = DateTimeOffset.FromUnixTimeSeconds(sourceDateEpoch).UtcDateTime;
        foreach (var file in Directory.EnumerateFiles(stagingDir, "*", SearchOption.AllDirectories)) { File.SetLastWriteTimeUtc(file, fixedUtc); }
        foreach (var dir in Directory.EnumerateDirectories(stagingDir, "*", SearchOption.AllDirectories)) { Directory.SetLastWriteTimeUtc(dir, fixedUtc); }
        Directory.SetLastWriteTimeUtc(stagingDir, fixedUtc);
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
