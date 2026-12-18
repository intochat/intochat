using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Aspire.Hosting;

public sealed record StagedKernelPointer(
    string Revision,
    Dictionary<string, string> Instances,
    string? PreviousRevision = null,
    DateTimeOffset UpdatedAt = default);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(StagedKernelPointer))]
internal sealed partial class StagedKernelJsonContext : JsonSerializerContext;

/// <summary>
/// Manages immutable per-revision, per-instance staged kernel binaries under
/// <c>artifacts/staged-kernel/rev-&lt;sha&gt;/&lt;instance&gt;/</c> and atomic pointer files so
/// Windows file locks on a running replica (e.g. <c>os-a</c>) never block staging or rollback of <c>os-b</c>.
/// </summary>
public static class StagedKernelStore
{
    public const string StagedRootRelative = "artifacts/staged-kernel";
    public const string PointerFileName = "current.json";
    public const string InstancesFolderName = "instances";
    public const string KernelAssemblyName = "IntoChat.OS.Kernel.dll";
    public const string KernelExecutableName = "IntoChat.OS.Kernel.exe";
    public const string KernelUnixExecutableName = "IntoChat.OS.Kernel";

    public static string StagedRoot(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        return Path.GetFullPath(Path.Combine(repoRoot, "artifacts", "staged-kernel"));
    }

    public static string PointerPath(string repoRoot)
        => Path.Combine(StagedRoot(repoRoot), PointerFileName);

    public static string InstancePointerPath(string repoRoot, string instanceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);
        return Path.Combine(StagedRoot(repoRoot), InstancesFolderName, $"{instanceName}.json");
    }

    public static string RevisionDirectory(string repoRoot, string revision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(revision);
        var normalized = NormalizeRevisionTag(revision);
        return Path.Combine(StagedRoot(repoRoot), normalized);
    }

    public static string InstanceRevisionDirectory(string repoRoot, string revision, string instanceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);
        return Path.Combine(RevisionDirectory(repoRoot, revision), instanceName);
    }

    public static string NormalizeRevisionTag(string revision)
    {
        var trimmed = revision.Trim();
        return trimmed.StartsWith("rev-", StringComparison.OrdinalIgnoreCase)
            ? "rev-" + trimmed[4..]
            : "rev-" + trimmed;
    }

    /// <summary>
    /// Stages immutable binaries once into <c>artifacts/staged-kernel/rev-&lt;sha&gt;/</c> and maps every
    /// <paramref name="instances"/> replica to that shared immutable entry binary so <c>os-a</c>/<c>os-b</c>
    /// share one shadow tree while <c>artifacts/bin/</c> remains 100% unlocked for <c>dotnet build</c>.
    /// </summary>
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

        var revTag = NormalizeRevisionTag(revision);
        var sharedTargetDir = RevisionDirectory(repoRoot, revTag);
        if (FindKernelEntryBinary(sharedTargetDir) is null)
        {
            CopyDirectoryImmutable(fullSource, sharedTargetDir);
        }

        var entryBinary = FindKernelEntryBinary(sharedTargetDir)
            ?? throw new FileNotFoundException(
                $"Staged kernel directory '{sharedTargetDir}' does not contain '{KernelAssemblyName}' or '{KernelExecutableName}'.",
                Path.Combine(sharedTargetDir, KernelAssemblyName));

        var staged = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var instance in instances)
        {
            if (string.IsNullOrWhiteSpace(instance))
            {
                continue;
            }

            staged[instance] = entryBinary;
        }

        return staged;
    }

    /// <summary>
    /// Stages a build output directory into an immutable content-fingerprinted shadow folder
    /// (<c>artifacts/staged-kernel/rev-&lt;fingerprint&gt;/</c>) so running kernel replicas never lock
    /// <c>artifacts/bin/IntoChat.OS.Kernel/</c> during <c>dotnet build</c>.
    /// </summary>
    public static string StageBuildOutputShadow(string repoRoot, string sourceBuildDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceBuildDir);

        var fullSource = Path.GetFullPath(sourceBuildDir);
        var entryBinary = FindKernelEntryBinary(fullSource)
            ?? throw new FileNotFoundException(
                $"Kernel build output directory '{fullSource}' does not contain '{KernelAssemblyName}' or '{KernelExecutableName}'.",
                Path.Combine(fullSource, KernelAssemblyName));

        var fingerprint = ComputeBuildFingerprint(entryBinary);
        var revTag = NormalizeRevisionTag(fingerprint);
        var targetDir = RevisionDirectory(repoRoot, revTag);
        if (FindKernelEntryBinary(targetDir) is null)
        {
            CopyDirectoryImmutable(fullSource, targetDir);
        }

        return FindKernelEntryBinary(targetDir)
            ?? throw new FileNotFoundException(
                $"Shadow kernel directory '{targetDir}' does not contain '{KernelAssemblyName}' or '{KernelExecutableName}'.",
                Path.Combine(targetDir, KernelAssemblyName));
    }

    internal static string ComputeBuildFingerprint(string entryBinaryPath)
    {
        var info = new FileInfo(entryBinaryPath);
        var input = $"{info.Name}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash)[..12];
    }

    public static StagedKernelPointer? ReadPointer(string repoRoot)
    {
        var path = PointerPath(repoRoot);
        if (!File.Exists(path))
        {
            return null;
        }

        return JsonSerializer.Deserialize(File.ReadAllText(path), StagedKernelJsonContext.Default.StagedKernelPointer);
    }

    public static StagedKernelPointer? ReadInstancePointer(string repoRoot, string instanceName)
    {
        var instPath = InstancePointerPath(repoRoot, instanceName);
        if (File.Exists(instPath))
        {
            return JsonSerializer.Deserialize(File.ReadAllText(instPath), StagedKernelJsonContext.Default.StagedKernelPointer);
        }

        return ReadPointer(repoRoot);
    }

    public static StagedKernelPointer WritePointer(
        string repoRoot,
        string revision,
        IReadOnlyDictionary<string, string> instances,
        string? previousRevision = null,
        DateTimeOffset? updatedAt = null)
    {
        var revTag = NormalizeRevisionTag(revision);
        var pointer = new StagedKernelPointer(
            Revision: revTag,
            Instances: new Dictionary<string, string>(instances, StringComparer.Ordinal),
            PreviousRevision: previousRevision,
            UpdatedAt: updatedAt ?? DateTimeOffset.UtcNow);
        WritePointerAtomically(PointerPath(repoRoot), pointer);
        return pointer;
    }

    /// <summary>
    /// Updates the pointer for a single replica (<paramref name="instanceName"/>) without mutating other replicas'
    /// staged binaries or per-instance pointers.
    /// </summary>
    public static StagedKernelPointer UpdateInstancePointer(
        string repoRoot,
        string instanceName,
        string revision,
        string binaryPath,
        string? previousRevision = null,
        DateTimeOffset? updatedAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(revision);
        ArgumentException.ThrowIfNullOrWhiteSpace(binaryPath);

        var revTag = NormalizeRevisionTag(revision);
        var current = ReadPointer(repoRoot);
        var merged = current is not null
            ? new Dictionary<string, string>(current.Instances, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        merged[instanceName] = Path.GetFullPath(binaryPath);

        var timestamp = updatedAt ?? DateTimeOffset.UtcNow;
        var globalPointer = new StagedKernelPointer(
            Revision: revTag,
            Instances: merged,
            PreviousRevision: previousRevision ?? current?.Revision,
            UpdatedAt: timestamp);
        WritePointerAtomically(PointerPath(repoRoot), globalPointer);

        var instancePointer = new StagedKernelPointer(
            Revision: revTag,
            Instances: new Dictionary<string, string>(StringComparer.Ordinal) { [instanceName] = Path.GetFullPath(binaryPath) },
            PreviousRevision: previousRevision,
            UpdatedAt: timestamp);
        WritePointerAtomically(InstancePointerPath(repoRoot, instanceName), instancePointer);

        return globalPointer;
    }

    public static bool TryResolveInstanceBinary(string repoRoot, string instanceName, out string binaryPath)
    {
        binaryPath = string.Empty;
        if (string.IsNullOrWhiteSpace(repoRoot) || string.IsNullOrWhiteSpace(instanceName))
        {
            return false;
        }

        var ptr = ReadInstancePointer(repoRoot, instanceName);
        if (ptr is null)
        {
            return false;
        }

        if (ptr.Instances.TryGetValue(instanceName, out var explicitPath) && !string.IsNullOrWhiteSpace(explicitPath))
        {
            var resolved = Path.IsPathRooted(explicitPath)
                ? Path.GetFullPath(explicitPath)
                : Path.GetFullPath(explicitPath, repoRoot);
            if (File.Exists(resolved))
            {
                binaryPath = resolved;
                return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(ptr.Revision))
        {
            var sharedDir = RevisionDirectory(repoRoot, ptr.Revision);
            if (FindKernelEntryBinary(sharedDir) is { } sharedFound)
            {
                binaryPath = sharedFound;
                return true;
            }

            var legacyInstanceDir = InstanceRevisionDirectory(repoRoot, ptr.Revision, instanceName);
            if (FindKernelEntryBinary(legacyInstanceDir) is { } legacyFound)
            {
                binaryPath = legacyFound;
                return true;
            }
        }

        return false;
    }

    public static string ResolveInstanceBinaryOrFallback(string repoRoot, string instanceName, string fallbackBinary)
        => TryResolveInstanceBinary(repoRoot, instanceName, out var resolved)
            ? resolved
            : fallbackBinary;

    public static string? FindDefaultBuildOutputDirectory(string repoRoot, string configuration = "Release")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration);

        var configLower = configuration.Trim().ToLowerInvariant();
        var fallbackConfig = string.Equals(configLower, "release", StringComparison.Ordinal) ? "Debug" : "Release";
        var fallbackLower = fallbackConfig.ToLowerInvariant();

        List<string> candidateRoots =
        [
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel", configLower),
            .. EnumerateMatchingPublishDirectories(repoRoot, configLower),
            Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "bin", configuration.Trim()),
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel", fallbackLower),
            .. EnumerateMatchingPublishDirectories(repoRoot, fallbackLower),
            Path.Combine(repoRoot, "src", "IntoChat.OS.Kernel", "bin", fallbackConfig),
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.OS.Kernel"),
        ];

        foreach (var root in candidateRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            if (FindKernelEntryBinary(root) is not null)
            {
                return root;
            }

            var nested = EnumerateKernelEntryDirectories(root)
                .OrderByDescending(static dir => Directory.GetLastWriteTimeUtc(dir))
                .FirstOrDefault();
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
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
                var dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    yield return dir;
                }
            }
        }
    }

    public static string? FindKernelEntryBinary(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }

        var dll = Path.Combine(directory, KernelAssemblyName);
        if (File.Exists(dll))
        {
            return dll;
        }

        var exe = Path.Combine(directory, KernelExecutableName);
        if (File.Exists(exe))
        {
            return exe;
        }

        var unixExe = Path.Combine(directory, KernelUnixExecutableName);
        return File.Exists(unixExe) ? unixExe : null;
    }

    private static void WritePointerAtomically(string path, StagedKernelPointer pointer)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var tempPath = Path.Combine(dir, $".tmp-{Guid.NewGuid():N}.json");
        var json = JsonSerializer.Serialize(pointer, StagedKernelJsonContext.Default.StagedKernelPointer) + Environment.NewLine;
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, path, overwrite: true);
    }

    private static void CopyDirectoryImmutable(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var dest = Path.Combine(targetDir, Path.GetFileName(file));
            File.Copy(file, dest, overwrite: true);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(subDir);
            CopyDirectoryImmutable(subDir, Path.Combine(targetDir, name));
        }
    }
}
