using System.Security.Cryptography;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.LocalDisk;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed record VfsProjectionReport(
    string ProjectedFolder,
    int ExportedToUserFolderCount,
    int ImportedFromUserFolderCount,
    int SkippedSecretOrHiddenCount);

public sealed class LocalVfsProjectionService
{
    public const string DefaultFolderName = "IntoChat Cloud";

    private readonly string _projectedRoot;

    public LocalVfsProjectionService(string? explicitProjectedFolder = null)
    {
        var raw = !string.IsNullOrWhiteSpace(explicitProjectedFolder)
            ? explicitProjectedFolder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DefaultFolderName);
        _projectedRoot = PathConfinement.Normalize(raw);
    }

    public string ProjectedRoot => _projectedRoot;

    public async Task<VfsProjectionReport> SyncBidirectionalAsync(
        string workspaceRoot,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        var confinedWorkspace = PathConfinement.Normalize(workspaceRoot);
        Directory.CreateDirectory(confinedWorkspace);
        Directory.CreateDirectory(_projectedRoot);
        PathConfinement.RequireNoLinks(confinedWorkspace);
        PathConfinement.RequireNoLinks(_projectedRoot);

        foreach (var canonical in VfsManifestCatalog.CanonicalRoots)
        {
            var sub = canonical.TrimStart('/');
            Directory.CreateDirectory(PathConfinement.ResolveUnder(confinedWorkspace, sub, refuseLinks: true));
            Directory.CreateDirectory(PathConfinement.ResolveUnder(_projectedRoot, sub, refuseLinks: true));
        }

        var exported = 0;
        var imported = 0;
        var skipped = 0;

        (var expCount, var expSkip) = await SyncTreeOneWayAsync(confinedWorkspace, _projectedRoot, ct).ConfigureAwait(false);
        exported += expCount;
        skipped += expSkip;

        (var impCount, var impSkip) = await SyncTreeOneWayAsync(_projectedRoot, confinedWorkspace, ct).ConfigureAwait(false);
        imported += impCount;
        skipped += impSkip;

        return new VfsProjectionReport(_projectedRoot, exported, imported, skipped);
    }

    private static async Task<(int Copied, int Skipped)> SyncTreeOneWayAsync(
        string sourceRoot,
        string destRoot,
        CancellationToken ct)
    {
        var copied = 0;
        var skipped = 0;
        foreach (var file in new DirectoryInfo(sourceRoot).EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true,
        }))
        {
            ct.ThrowIfCancellationRequested();
            var rel = ConfinedDiskStorage.Relative(sourceRoot, file.FullName);
            if (!IsAllowedRelativePath(rel))
            {
                skipped++;
                continue;
            }

            var targetPath = SafeRelativePath.Parse(rel).ResolveUnder(destRoot);
            PathConfinement.RequireNoLinks(Path.GetDirectoryName(targetPath) ?? destRoot);

            if (File.Exists(targetPath))
            {
                var targetInfo = new FileInfo(targetPath);
                if (targetInfo.LastWriteTimeUtc >= file.LastWriteTimeUtc && targetInfo.Length == file.Length)
                {
                    continue;
                }

                if (targetInfo.LastWriteTimeUtc > file.LastWriteTimeUtc)
                {
                    continue;
                }

                var srcHash = SHA256.HashData(await File.ReadAllBytesAsync(file.FullName, ct).ConfigureAwait(false));
                var dstHash = SHA256.HashData(await File.ReadAllBytesAsync(targetPath, ct).ConfigureAwait(false));
                if (CryptographicOperations.FixedTimeEquals(srcHash, dstHash))
                {
                    continue;
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            var stage = targetPath + "." + Guid.NewGuid().ToString("N")[..8] + ConfinedDiskStorage.PartialSuffix;
            var bytes = await File.ReadAllBytesAsync(file.FullName, ct).ConfigureAwait(false);
            await File.WriteAllBytesAsync(stage, bytes, ct).ConfigureAwait(false);
            File.Move(stage, targetPath, overwrite: true);
            File.SetLastWriteTimeUtc(targetPath, file.LastWriteTimeUtc);
            copied++;
        }

        return (copied, skipped);
    }

    public static bool IsAllowedRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || !SafeRelativePath.TryParse(relativePath, out var safe))
        {
            return false;
        }

        foreach (var segment in safe.Value.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (WorkspaceNames.IsHiddenOrSecretSegment(segment)
                || segment.EndsWith(ConfinedDiskStorage.PartialSuffix, StringComparison.OrdinalIgnoreCase)
                || string.Equals(segment, ConfinedDiskStorage.DefaultTrashName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}
