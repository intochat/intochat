using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Release.Hosting;

public static class StagedKernelArtifacts
{
    public const string KernelAssemblyName = "IntoChat.OS.Kernel.dll";
    public const string KernelExecutableName = "IntoChat.OS.Kernel.exe";
    public const string KernelUnixExecutableName = "IntoChat.OS.Kernel";

    public static Dictionary<string, string> StageRevision(
        string repoRoot,
        string revision,
        string sourceBuildDir,
        IEnumerable<string> instances)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(revision);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceBuildDir);
        ArgumentNullException.ThrowIfNull(instances);

        var fullSource = Path.GetFullPath(sourceBuildDir);
        if (!Directory.Exists(fullSource))
        {
            throw new DirectoryNotFoundException($"Kernel build output directory '{fullSource}' does not exist.");
        }

        var sharedTargetDir = StagedKernelStore.RevisionDirectory(repoRoot, StagedKernelStore.NormalizeRevisionTag(revision));
        var entryBinary = StageIntoDirectory(fullSource, sharedTargetDir, $"Staged kernel directory '{sharedTargetDir}'");
        var staged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var instance in instances.Where(static i => !string.IsNullOrWhiteSpace(i)))
        {
            staged[instance] = entryBinary;
        }

        return staged;
    }

    public static string StageBuildOutputShadow(string repoRoot, string sourceBuildDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceBuildDir);

        var fullSource = Path.GetFullPath(sourceBuildDir);
        var entryBinary = FindKernelEntryBinary(fullSource)
            ?? throw new FileNotFoundException(
                $"Kernel build output directory '{fullSource}' does not contain '{KernelAssemblyName}' or '{KernelExecutableName}'.",
                Path.Combine(fullSource, KernelAssemblyName));

        var revTag = StagedKernelStore.NormalizeRevisionTag(ComputeBuildFingerprint(entryBinary));
        var targetDir = StagedKernelStore.RevisionDirectory(repoRoot, revTag);
        return StageIntoDirectory(fullSource, targetDir, $"Shadow kernel directory '{targetDir}'");
    }

    public static string ComputeBuildFingerprint(string entryBinaryPath)
    {
        var info = new FileInfo(entryBinaryPath);
        var hostInfo = info.DirectoryName is { Length: > 0 } dir ? new FileInfo(Path.Combine(dir, "IntoChat.OS.Host.dll")) : null;
        var hostStamp = hostInfo is { Exists: true } ? $"|{hostInfo.Length}|{hostInfo.LastWriteTimeUtc.Ticks}" : string.Empty;
        var input = $"{info.Name}|{info.Length}|{info.LastWriteTimeUtc.Ticks}{hostStamp}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash)[..12];
    }

    public static string? FindDefaultBuildOutputDirectory(string repoRoot, string configuration = "Release")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration);

        foreach (var root in EnumerateCandidateBuildRoots(repoRoot, configuration).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) { continue; }
            if (FindKernelEntryBinary(root) is not null) { return root; }
            if (EnumerateKernelEntryDirectories(root).OrderByDescending(static dir => Directory.GetLastWriteTimeUtc(dir)).FirstOrDefault() is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    public static string? FindKernelEntryBinary(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }

        foreach (var name in new[] { KernelAssemblyName, KernelExecutableName, KernelUnixExecutableName })
        {
            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string StageIntoDirectory(string fullSource, string targetDir, string missingLabel)
    {
        if (FindKernelEntryBinary(targetDir) is null)
        {
            CopyDirectoryImmutable(fullSource, targetDir);
        }

        return FindKernelEntryBinary(targetDir)
            ?? throw new FileNotFoundException(
                $"{missingLabel} does not contain '{KernelAssemblyName}' or '{KernelExecutableName}'.",
                Path.Combine(targetDir, KernelAssemblyName));
    }

    private static IEnumerable<string> EnumerateCandidateBuildRoots(string repoRoot, string configuration)
    {
        var configLower = configuration.Trim().ToLowerInvariant();
        var fallbackConfig = string.Equals(configLower, "release", StringComparison.Ordinal) ? "Debug" : "Release";
        var fallbackLower = fallbackConfig.ToLowerInvariant();
        return
        [
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel", configLower),
            .. EnumerateMatchingPublishDirectories(repoRoot, configLower),
            Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "bin", configuration.Trim()),
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel", fallbackLower),
            .. EnumerateMatchingPublishDirectories(repoRoot, fallbackLower),
            Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "bin", fallbackConfig),
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel"),
        ];
    }

    private static IEnumerable<string> EnumerateMatchingPublishDirectories(string repoRoot, string configLower)
    {
        var publishRoot = Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.OS.Kernel");
        if (!Directory.Exists(publishRoot))
        {
            yield break;
        }

        foreach (var dir in Directory.EnumerateDirectories(publishRoot, $"{configLower}*", SearchOption.TopDirectoryOnly)
            .OrderByDescending(static d => Directory.GetLastWriteTimeUtc(d)))
        {
            yield return dir;
        }
    }

    private static IEnumerable<string> EnumerateKernelEntryDirectories(string root)
    {
        string[] entryNames = [KernelAssemblyName, KernelExecutableName, KernelUnixExecutableName];
        foreach (var entryName in entryNames)
        {
            foreach (var file in Directory.EnumerateFiles(root, entryName, SearchOption.AllDirectories))
            {
                if (Path.GetDirectoryName(file) is { Length: > 0 } dir)
                {
                    yield return dir;
                }
            }
        }
    }

    private static void CopyDirectoryImmutable(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            CopyDirectoryImmutable(subDir, Path.Combine(targetDir, Path.GetFileName(subDir)));
        }
    }
}
