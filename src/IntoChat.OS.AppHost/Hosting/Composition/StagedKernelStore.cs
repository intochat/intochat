using ReleaseStagedKernelPointer = IntoChat.OS.Release.Hosting.StagedKernelPointer;
using ReleaseStagedKernelStore = IntoChat.OS.Release.Hosting.StagedKernelStore;

namespace IntoChat.OS.Aspire.Hosting;

public static class StagedKernelStore
{
    public const string StagedRootRelative = ReleaseStagedKernelStore.StagedRootRelative;
    public const string PointerFileName = ReleaseStagedKernelStore.PointerFileName;
    public const string InstancesFolderName = ReleaseStagedKernelStore.InstancesFolderName;
    public const string KernelAssemblyName = ReleaseStagedKernelStore.KernelAssemblyName;
    public const string KernelExecutableName = ReleaseStagedKernelStore.KernelExecutableName;
    public const string KernelUnixExecutableName = ReleaseStagedKernelStore.KernelUnixExecutableName;

    public static string StagedRoot(string repoRoot)
        => ReleaseStagedKernelStore.StagedRoot(repoRoot);

    public static string PointerPath(string repoRoot)
        => ReleaseStagedKernelStore.PointerPath(repoRoot);

    public static string InstancePointerPath(string repoRoot, string instanceName)
        => ReleaseStagedKernelStore.InstancePointerPath(repoRoot, instanceName);

    public static string RevisionDirectory(string repoRoot, string revision)
        => ReleaseStagedKernelStore.RevisionDirectory(repoRoot, revision);

    public static string InstanceRevisionDirectory(string repoRoot, string revision, string instanceName)
        => ReleaseStagedKernelStore.InstanceRevisionDirectory(repoRoot, revision, instanceName);

    public static string NormalizeRevisionTag(string revision)
        => ReleaseStagedKernelStore.NormalizeRevisionTag(revision);

    public static Dictionary<string, string> StageRevision(
        string repoRoot,
        string revision,
        string sourceBuildDir,
        IEnumerable<string> instances)
        => ReleaseStagedKernelStore.StageRevision(repoRoot, revision, sourceBuildDir, instances);

    public static string StageBuildOutputShadow(string repoRoot, string sourceBuildDir)
        => ReleaseStagedKernelStore.StageBuildOutputShadow(repoRoot, sourceBuildDir);

    internal static string ComputeBuildFingerprint(string entryBinaryPath)
        => ReleaseStagedKernelStore.ComputeBuildFingerprint(entryBinaryPath);

    public static ReleaseStagedKernelPointer? ReadPointer(string repoRoot)
        => ReleaseStagedKernelStore.ReadPointer(repoRoot);

    public static ReleaseStagedKernelPointer? ReadInstancePointer(string repoRoot, string instanceName)
        => ReleaseStagedKernelStore.ReadInstancePointer(repoRoot, instanceName);

    public static ReleaseStagedKernelPointer WritePointer(
        string repoRoot,
        string revision,
        IReadOnlyDictionary<string, string> instances,
        string? previousRevision = null,
        DateTimeOffset? updatedAt = null)
        => ReleaseStagedKernelStore.WritePointer(repoRoot, revision, instances, previousRevision, updatedAt);

    public static ReleaseStagedKernelPointer UpdateInstancePointer(
        string repoRoot,
        string instanceName,
        string revision,
        string binaryPath,
        string? previousRevision = null,
        DateTimeOffset? updatedAt = null)
        => ReleaseStagedKernelStore.UpdateInstancePointer(repoRoot, instanceName, revision, binaryPath, previousRevision, updatedAt);

    public static bool TryResolveInstanceBinary(string repoRoot, string instanceName, out string binaryPath)
        => ReleaseStagedKernelStore.TryResolveInstanceBinary(repoRoot, instanceName, out binaryPath);

    public static string ResolveInstanceBinaryOrFallback(string repoRoot, string instanceName, string fallbackBinary)
        => ReleaseStagedKernelStore.ResolveInstanceBinaryOrFallback(repoRoot, instanceName, fallbackBinary);

    public static string? FindDefaultBuildOutputDirectory(string repoRoot, string configuration = "Release")
        => ReleaseStagedKernelStore.FindDefaultBuildOutputDirectory(repoRoot, configuration);

    public static string? FindKernelEntryBinary(string directory)
        => ReleaseStagedKernelStore.FindKernelEntryBinary(directory);
}
