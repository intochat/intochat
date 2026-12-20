using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace IntoChat.OS.Release.Distribution;

public sealed record InitramfsEntry(string RelativePath, byte[] Content, int ModeOctal = 493);

public static class SovereignInitramfsPacker
{
    public const int DirectoryMode = 0x41ED;
    public const int ExecutableFileMode = 0x81ED;
    public const int RegularFileMode = 0x81A4;

    public static byte[] BuildDeterministicInitramfsArchive(
        string repoRoot,
        string architecture = "x86_64",
        long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch,
        bool requireCompiledEarlyInit = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var earlyInitBytes = ResolveEarlyInitBinary(repoRoot, architecture, requireCompiledEarlyInit);
        var entries = new List<InitramfsEntry>
        {
            new("init", earlyInitBytes, ExecutableFileMode),
        };
        AddFirmwareAllowlistMetadataIfPresent(repoRoot, entries);

        var rawCpio = BuildNewcCpioBytes(entries, sourceDateEpoch);
        using var outMs = new MemoryStream();
        using (var zst = new ZLibStream(outMs, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zst.Write(rawCpio);
        }

        return outMs.ToArray();
    }

    public static byte[] BuildNewcCpioBytes(IReadOnlyList<InitramfsEntry> entries, long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch)
    {
        ArgumentNullException.ThrowIfNull(entries);
        using var ms = new MemoryStream();
        uint inode = 1;
        foreach (var dir in CollectParentDirectories(entries))
        {
            WriteNewcRecord(ms, inode++, DirectoryMode, sourceDateEpoch, dir, []);
        }

        foreach (var entry in entries.OrderBy(static e => NormalizePath(e.RelativePath), StringComparer.Ordinal))
        {
            var mode = entry.ModeOctal <= 0xFFF ? (0x8000 | entry.ModeOctal) : entry.ModeOctal;
            WriteNewcRecord(ms, inode++, mode, sourceDateEpoch, NormalizePath(entry.RelativePath), entry.Content);
        }

        WriteNewcRecord(ms, 0, 0, 0, "TRAILER!!!", [], nlinkOverride: 1);
        PadToBoundary(ms, 512);
        return ms.ToArray();
    }

    public static bool TryBuildWithSystemUkify(string repoRoot, string arch, string dmVerityRootHash, byte[] initrdBytes, out byte[] ukiBytes)
    {
        ukiBytes = [];
        var vmlinuz = Environment.GetEnvironmentVariable("INTOCHAT_VMLINUZ_PATH") ?? Path.Combine(repoRoot, "artifacts", "os-image", arch, "vmlinuz");
        if (!File.Exists("/usr/bin/ukify") || !File.Exists(vmlinuz)) { return false; }
        var tmpDir = Path.Combine(Path.GetTempPath(), $"ic-ukify-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            var initrdPath = Path.Combine(tmpDir, "initrd.cpio.zst");
            var outUki = Path.Combine(tmpDir, "uki.efi");
            File.WriteAllBytes(initrdPath, initrdBytes);
            var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/ukify") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in (string[])["build", "--linux=" + vmlinuz, "--initrd=" + initrdPath, "--cmdline=quiet loglevel=0 nvidia-drm.modeset=1 intochat.verity_roothash=" + dmVerityRootHash, "--output=" + outUki]) { psi.ArgumentList.Add(arg); }
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null || !proc.WaitForExit(20000) || proc.ExitCode != 0 || !File.Exists(outUki)) { return false; }
            ukiBytes = File.ReadAllBytes(outUki);
            return ukiBytes.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception) { return false; }
        finally { if (Directory.Exists(tmpDir)) { Directory.Delete(tmpDir, recursive: true); } }
    }

    private static byte[] ResolveEarlyInitBinary(string repoRoot, string arch, bool requireCompiled)
    {
        string[] candidates =
        [
            Environment.GetEnvironmentVariable("INTOCHAT_EARLY_INIT_PATH") ?? string.Empty,
            Path.Combine(repoRoot, "artifacts", "os-image", arch, "intochat_early_init"),
            Path.Combine("/tmp", "intochat_early_init_build", "intochat_early_init"),
        ];
        var found = candidates.FirstOrDefault(static p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
        if (found is not null)
        {
            return File.ReadAllBytes(found);
        }

        return requireCompiled
            ? throw new FileNotFoundException($"Production Sovereign OS packaging requires compiled C++20 'intochat_early_init' binary for '{arch}'.")
            : [0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1, 0, .. Encoding.ASCII.GetBytes($"intochat_early_init:{arch}:abi1")];
    }

    private static void AddFirmwareAllowlistMetadataIfPresent(string repoRoot, List<InitramfsEntry> entries)
    {
        var allowlist = Path.Combine(repoRoot, "eng", "os-image", "firmware", "firmware-allowlist.json");
        if (File.Exists(allowlist))
        {
            entries.Add(new InitramfsEntry("etc/intochat-firmware-allowlist.json", File.ReadAllBytes(allowlist), RegularFileMode));
        }
    }

    private static IReadOnlyList<string> CollectParentDirectories(IReadOnlyList<InitramfsEntry> entries)
    {
        var dirs = new SortedSet<string>(StringComparer.Ordinal) { "dev", "proc", "run", "sys", "sysroot" };
        foreach (var entry in entries)
        {
            var norm = NormalizePath(entry.RelativePath);
            var idx = norm.IndexOf('/', StringComparison.Ordinal);
            while (idx > 0)
            {
                _ = dirs.Add(norm[..idx]);
                idx = norm.IndexOf('/', idx + 1);
            }
        }

        return [.. dirs];
    }

    private static void WriteNewcRecord(
        MemoryStream ms,
        uint inode,
        int mode,
        long mtime,
        string name,
        ReadOnlySpan<byte> content,
        uint? nlinkOverride = null)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var namesize = (uint)(nameBytes.Length + 1);
        var isDir = (mode & 0xF000) == 0x4000;
        var nlink = nlinkOverride ?? (isDir ? 2U : 1U);
        var inv = CultureInfo.InvariantCulture;
        var hdr = string.Create(
            inv,
            $"070701{inode:X8}{(uint)mode:X8}{0U:X8}{0U:X8}{nlink:X8}{(uint)mtime:X8}{(uint)content.Length:X8}{0U:X8}{0U:X8}{0U:X8}{0U:X8}{namesize:X8}{0U:X8}");
        ms.Write(Encoding.ASCII.GetBytes(hdr));
        ms.Write(nameBytes);
        ms.WriteByte(0);
        PadToBoundary(ms, 4);
        if (!content.IsEmpty)
        {
            ms.Write(content);
            PadToBoundary(ms, 4);
        }
    }

    private static void PadToBoundary(MemoryStream ms, int align)
    {
        var rem = (int)(ms.Position % align);
        if (rem != 0)
        {
            ms.Write(new byte[align - rem]);
        }
    }

    private static string NormalizePath(string path)
        => path.Replace('\\', '/').Trim('/');
}
