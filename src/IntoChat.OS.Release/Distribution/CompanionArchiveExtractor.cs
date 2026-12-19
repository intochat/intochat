using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Release.Distribution;

internal static class CompanionArchiveExtractor
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<string[]> ExtractVerifiedAssetAsync(
        string verifiedTempFile,
        CompanionAssetDescriptor asset,
        string stageDir,
        CancellationToken ct)
    {
        Directory.CreateDirectory(stageDir);
        var isPosix = !asset.Rid.StartsWith("win-", StringComparison.OrdinalIgnoreCase);
        if (asset.ArchiveKind == CompanionArchiveKind.RawFile)
        {
            return [await StageRawFileAsync(verifiedTempFile, asset, stageDir, isPosix, ct).ConfigureAwait(false)];
        }

        var wanted = new HashSet<string>(asset.ExtractedBinaryNames, StringComparer.OrdinalIgnoreCase);
        var staged = asset.ArchiveKind == CompanionArchiveKind.Zip
            ? await ExtractZipEntriesAsync(verifiedTempFile, stageDir, wanted, ct).ConfigureAwait(false)
            : await ExtractTarGzEntriesAsync(verifiedTempFile, stageDir, wanted, isPosix, ct).ConfigureAwait(false);

        var missing = wanted.Where(w => !staged.Any(s => string.Equals(Path.GetFileName(s), w, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidOperationException($"Archive '{asset.AssetFileName}' did not contain expected binary '{string.Join(", ", missing)}'.");
        }

        return [.. staged];
    }

    public static async Task CreateTarGzAsync(string sourceDir, string targetPath, CancellationToken cancellationToken)
    {
        if (File.Exists(targetPath)) { File.Delete(targetPath); }
        if (!OperatingSystem.IsWindows())
        {
            await RunCheckedAsync("tar", ["-czf", targetPath, "-C", sourceDir, "."], sourceDir, cancellationToken).ConfigureAwait(false);
            return;
        }

        await using var fs = File.Create(targetPath);
        await using var gz = new GZipStream(fs, CompressionLevel.Optimal);
        await TarFile.CreateFromDirectoryAsync(sourceDir, gz, includeBaseDirectory: false, cancellationToken).ConfigureAwait(false);
    }

    public static void CopyDirectoryPreservingLinks(string sourceDir, string targetDir)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(targetDir);
            if (HostProcess.Run(new HostProcessRequest("cp", ["-a", Path.Combine(sourceDir, "."), targetDir])).ExitCode == 0)
            {
                return;
            }
        }

        CopyDirectoryManaged(sourceDir, targetDir);
    }

    public static void CopyDirectoryManaged(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            CopyFileOrSymlink(file, Path.Combine(targetDir, Path.GetFileName(file)));
        }

        foreach (var sub in Directory.GetDirectories(sourceDir))
        {
            CopyDirectoryOrSymlink(sub, Path.Combine(targetDir, Path.GetFileName(sub)));
        }
    }

    public static void SetExecutableIfPosix(string path)
    {
        if (!OperatingSystem.IsWindows() && File.Exists(path))
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    public static Task RunCheckedAsync(
        string fileName,
        IReadOnlyList<string> args,
        string workingDirectory,
        CancellationToken cancellationToken,
        IReadOnlyList<string>? forwardEnv = null)
        => HostProcess.RunCheckedAsync(new HostProcessRequest(fileName, args)
        {
            WorkingDirectory = workingDirectory,
            InheritConsole = true,
            CreateNoWindow = false,
            Forward = forwardEnv ?? [],
        }, cancellationToken);

    private static async Task<string> StageRawFileAsync(
        string verifiedTempFile,
        CompanionAssetDescriptor asset,
        string stageDir,
        bool isPosix,
        CancellationToken ct)
    {
        var rel = string.IsNullOrWhiteSpace(asset.TargetRelativePath) ? asset.AssetFileName : asset.TargetRelativePath;
        var dest = Path.Combine(stageDir, rel.Replace('/', Path.DirectorySeparatorChar));
        if (Path.GetDirectoryName(dest) is { Length: > 0 } parent) { Directory.CreateDirectory(parent); }

        if (rel.EndsWith(".sh", StringComparison.OrdinalIgnoreCase) || rel.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
        {
            var normalized = (await File.ReadAllTextAsync(verifiedTempFile, ct).ConfigureAwait(false)).Replace("\r\n", "\n", StringComparison.Ordinal);
            await File.WriteAllTextAsync(dest, normalized, Utf8NoBom, ct).ConfigureAwait(false);
        }
        else
        {
            File.Copy(verifiedTempFile, dest, overwrite: true);
        }

        if (isPosix || rel.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)) { SetExecutableIfPosix(dest); }
        return dest;
    }

    private static async Task<List<string>> ExtractZipEntriesAsync(string zipPath, string stageDir, HashSet<string> wanted, CancellationToken ct)
    {
        var staged = new List<string>();
        await using var fs = File.OpenRead(zipPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            var fileName = Path.GetFileName(entry.FullName);
            if (string.IsNullOrWhiteSpace(fileName) || !wanted.Contains(fileName)) { continue; }
            var dest = Path.Combine(stageDir, fileName);
            await using var entryStream = entry.Open();
            await using var outStream = File.Create(dest);
            await entryStream.CopyToAsync(outStream, ct).ConfigureAwait(false);
            staged.Add(dest);
        }

        return staged;
    }

    private static async Task<List<string>> ExtractTarGzEntriesAsync(string tarGzPath, string stageDir, HashSet<string> wanted, bool isPosix, CancellationToken ct)
    {
        var staged = new List<string>();
        await using var fs = File.OpenRead(tarGzPath);
        await using var gz = new GZipStream(fs, CompressionMode.Decompress);
        await using var tar = new TarReader(gz);
        while (await tar.GetNextEntryAsync(copyData: false, ct).ConfigureAwait(false) is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) { continue; }
            var fileName = Path.GetFileName(entry.Name);
            if (string.IsNullOrWhiteSpace(fileName) || !wanted.Contains(fileName)) { continue; }
            var dest = Path.Combine(stageDir, fileName);
            await WriteTarEntryAsync(entry, dest, ct).ConfigureAwait(false);
            if (isPosix) { SetExecutableIfPosix(dest); }
            staged.Add(dest);
        }

        return staged;
    }

    private static async Task WriteTarEntryAsync(TarEntry entry, string dest, CancellationToken ct)
    {
        if (entry.DataStream is not null)
        {
            await using var outStream = File.Create(dest);
            await entry.DataStream.CopyToAsync(outStream, ct).ConfigureAwait(false);
            return;
        }

        await File.WriteAllBytesAsync(dest, [], ct).ConfigureAwait(false);
    }

    private static void CopyFileOrSymlink(string source, string dest)
    {
        if (new FileInfo(source).LinkTarget is { Length: > 0 } linkTarget)
        {
            if (File.Exists(dest)) { File.Delete(dest); }
            File.CreateSymbolicLink(dest, linkTarget);
            return;
        }

        File.Copy(source, dest, overwrite: true);
    }

    private static void CopyDirectoryOrSymlink(string source, string dest)
    {
        if (new DirectoryInfo(source).LinkTarget is { Length: > 0 } linkTarget)
        {
            if (Directory.Exists(dest)) { Directory.Delete(dest, recursive: true); }
            File.CreateSymbolicLink(dest, linkTarget);
            return;
        }

        CopyDirectoryManaged(source, dest);
    }
}
