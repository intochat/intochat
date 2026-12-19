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

public static class StagedKernelStore
{
    public const string StagedRootRelative = "artifacts/staged-kernel";
    public const string PointerFileName = "current.json";
    public const string InstancesFolderName = "instances";
    public const string KernelAssemblyName = StagedKernelArtifacts.KernelAssemblyName;
    public const string KernelExecutableName = StagedKernelArtifacts.KernelExecutableName;
    public const string KernelUnixExecutableName = StagedKernelArtifacts.KernelUnixExecutableName;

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
        return Path.Combine(StagedRoot(repoRoot), NormalizeRevisionTag(revision));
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

    public static Dictionary<string, string> StageRevision(
        string repoRoot,
        string revision,
        string sourceBuildDir,
        IEnumerable<string> instances)
        => StagedKernelArtifacts.StageRevision(repoRoot, revision, sourceBuildDir, instances);

    public static string StageBuildOutputShadow(string repoRoot, string sourceBuildDir)
        => StagedKernelArtifacts.StageBuildOutputShadow(repoRoot, sourceBuildDir);

    internal static string ComputeBuildFingerprint(string entryBinaryPath)
        => StagedKernelArtifacts.ComputeBuildFingerprint(entryBinaryPath);

    public static StagedKernelPointer? ReadPointer(string repoRoot)
    {
        var path = PointerPath(repoRoot);
        return File.Exists(path)
            ? JsonSerializer.Deserialize(File.ReadAllText(path), StagedKernelJsonContext.Default.StagedKernelPointer)
            : null;
    }

    public static StagedKernelPointer? ReadInstancePointer(string repoRoot, string instanceName)
    {
        var instPath = InstancePointerPath(repoRoot, instanceName);
        return File.Exists(instPath)
            ? JsonSerializer.Deserialize(File.ReadAllText(instPath), StagedKernelJsonContext.Default.StagedKernelPointer)
            : ReadPointer(repoRoot);
    }

    public static StagedKernelPointer WritePointer(
        string repoRoot,
        string revision,
        IReadOnlyDictionary<string, string> instances,
        string? previousRevision = null,
        DateTimeOffset? updatedAt = null)
    {
        var pointer = new StagedKernelPointer(
            NormalizeRevisionTag(revision),
            new Dictionary<string, string>(instances, StringComparer.Ordinal),
            previousRevision,
            updatedAt ?? DateTimeOffset.UtcNow);
        WritePointerAtomically(PointerPath(repoRoot), pointer);
        return pointer;
    }

    public static StagedKernelPointer UpdateInstancePointer(string repoRoot, string instanceName, string revision, string binaryPath, string? previousRevision = null, DateTimeOffset? updatedAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(revision);
        ArgumentException.ThrowIfNullOrWhiteSpace(binaryPath);

        var revTag = NormalizeRevisionTag(revision);
        var current = ReadPointer(repoRoot);
        var merged = current is not null ? new Dictionary<string, string>(current.Instances, StringComparer.Ordinal) : new Dictionary<string, string>(StringComparer.Ordinal);
        merged[instanceName] = Path.GetFullPath(binaryPath);

        var timestamp = updatedAt ?? DateTimeOffset.UtcNow;
        var globalPointer = new StagedKernelPointer(revTag, merged, previousRevision ?? current?.Revision, timestamp);
        WritePointerAtomically(PointerPath(repoRoot), globalPointer);

        var instancePointer = new StagedKernelPointer(revTag, new Dictionary<string, string>(StringComparer.Ordinal) { [instanceName] = Path.GetFullPath(binaryPath) }, previousRevision, timestamp);
        WritePointerAtomically(InstancePointerPath(repoRoot, instanceName), instancePointer);
        return globalPointer;
    }

    public static bool TryResolveInstanceBinary(string repoRoot, string instanceName, out string binaryPath)
    {
        binaryPath = string.Empty;
        if (string.IsNullOrWhiteSpace(repoRoot) || string.IsNullOrWhiteSpace(instanceName) || ReadInstancePointer(repoRoot, instanceName) is not { } ptr)
        {
            return false;
        }

        if (ptr.Instances.TryGetValue(instanceName, out var explicitPath) && !string.IsNullOrWhiteSpace(explicitPath))
        {
            var resolved = Path.IsPathRooted(explicitPath) ? Path.GetFullPath(explicitPath) : Path.GetFullPath(explicitPath, repoRoot);
            if (File.Exists(resolved))
            {
                binaryPath = resolved;
                return true;
            }
        }

        return TryResolveFromRevision(repoRoot, instanceName, ptr.Revision, out binaryPath);
    }

    public static string ResolveInstanceBinaryOrFallback(string repoRoot, string instanceName, string fallbackBinary)
        => TryResolveInstanceBinary(repoRoot, instanceName, out var resolved) ? resolved : fallbackBinary;

    public static string? FindDefaultBuildOutputDirectory(string repoRoot, string configuration = "Release")
        => StagedKernelArtifacts.FindDefaultBuildOutputDirectory(repoRoot, configuration);

    public static string? FindKernelEntryBinary(string directory)
        => StagedKernelArtifacts.FindKernelEntryBinary(directory);

    private static bool TryResolveFromRevision(string repoRoot, string instanceName, string? revision, out string binaryPath)
    {
        binaryPath = string.Empty;
        if (string.IsNullOrWhiteSpace(revision))
        {
            return false;
        }

        if (FindKernelEntryBinary(RevisionDirectory(repoRoot, revision)) is { } sharedFound)
        {
            binaryPath = sharedFound;
            return true;
        }

        if (FindKernelEntryBinary(InstanceRevisionDirectory(repoRoot, revision, instanceName)) is { } legacyFound)
        {
            binaryPath = legacyFound;
            return true;
        }

        return false;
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
}
