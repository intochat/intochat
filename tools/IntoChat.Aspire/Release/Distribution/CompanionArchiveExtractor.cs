using System.Formats.Tar;
using System.IO.Compression;
using IntoChat.Host.Execution;

namespace IntoChat.Release.Distribution;

internal static class CompanionArchiveExtractor
{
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
