using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.LocalDisk;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed class LocalVfsProjectionService
{
    public const string DefaultFolderName = "IntoChat Cloud";

    private readonly string _projectedRoot;
    private readonly TimeProvider _clock;

    public LocalVfsProjectionService(string? explicitProjectedFolder = null, TimeProvider? clock = null)
    {
        var raw = !string.IsNullOrWhiteSpace(explicitProjectedFolder)
            ? explicitProjectedFolder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DefaultFolderName);
        _projectedRoot = PathConfinement.Normalize(raw);
        _clock = clock ?? TimeProvider.System;
    }

    public string ProjectedRoot => _projectedRoot;

    public async Task<VfsProjectionReport> SyncBidirectionalAsync(string workspaceRoot, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        var confinedWorkspace = PrepareProjectionRoots(workspaceRoot);
        var statePath = Path.Combine(confinedWorkspace, LocalVfsSyncStateHelper.SyncStateFileName);
        var state = await LocalVfsSyncStateHelper.LoadSyncStateAsync(statePath, ct).ConfigureAwait(false);

        var (wsFiles, wsSkipped) = LocalVfsSyncStateHelper.ScanAllowedFiles(confinedWorkspace, ct);
        var (projFiles, projSkipped) = LocalVfsSyncStateHelper.ScanAllowedFiles(_projectedRoot, ct);
        var acc = new SyncAccumulator(wsSkipped + projSkipped, _clock.GetUtcNow().UtcTicks, state);

        await ReconcileAllPathsAsync(confinedWorkspace, wsFiles, projFiles, state, acc, ct).ConfigureAwait(false);
        await LocalVfsSyncStateHelper.SaveSyncStateAsync(statePath, new VfsProjectionSyncState { SyncedFiles = acc.NextSynced, Tombstones = acc.NextTombstones }, ct).ConfigureAwait(false);
        return new VfsProjectionReport(_projectedRoot, acc.Exported, acc.Imported, acc.Skipped, acc.Deleted);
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

    internal static Task<byte[]> ComputeFileSha256Async(string path, CancellationToken ct)
        => LocalVfsSyncStateHelper.ComputeFileSha256Async(path, ct);

    private string PrepareProjectionRoots(string workspaceRoot)
    {
        var confinedWorkspace = PathConfinement.Normalize(workspaceRoot);
        _ = Directory.CreateDirectory(confinedWorkspace);
        _ = Directory.CreateDirectory(_projectedRoot);
        PathConfinement.RequireNoLinks(confinedWorkspace);
        PathConfinement.RequireNoLinks(_projectedRoot);

        foreach (var canonical in VfsManifestCatalog.CanonicalRoots)
        {
            var sub = canonical.TrimStart('/');
            _ = Directory.CreateDirectory(PathConfinement.ResolveUnder(confinedWorkspace, sub, refuseLinks: true));
            _ = Directory.CreateDirectory(PathConfinement.ResolveUnder(_projectedRoot, sub, refuseLinks: true));
        }

        return confinedWorkspace;
    }

    private async Task ReconcileAllPathsAsync(
        string confinedWorkspace,
        Dictionary<string, FileInfo> wsFiles,
        Dictionary<string, FileInfo> projFiles,
        VfsProjectionSyncState state,
        SyncAccumulator acc,
        CancellationToken ct)
    {
        var allPaths = new HashSet<string>(wsFiles.Keys, StringComparer.Ordinal);
        allPaths.UnionWith(projFiles.Keys);
        allPaths.UnionWith(state.SyncedFiles.Keys);

        foreach (var rel in allPaths)
        {
            ct.ThrowIfCancellationRequested();
            await ReconcileSinglePathAsync(rel, confinedWorkspace, wsFiles, projFiles, state, acc, ct).ConfigureAwait(false);
        }
    }

    private async Task ReconcileSinglePathAsync(
        string rel,
        string confinedWorkspace,
        Dictionary<string, FileInfo> wsFiles,
        Dictionary<string, FileInfo> projFiles,
        VfsProjectionSyncState state,
        SyncAccumulator acc,
        CancellationToken ct)
    {
        var hasWs = wsFiles.TryGetValue(rel, out var wsFile);
        var hasProj = projFiles.TryGetValue(rel, out var projFile);
        var wasSynced = state.SyncedFiles.TryGetValue(rel, out var prevRecord);

        if (hasWs && hasProj)
        {
            await SyncBothSidesAsync(rel, wsFile!, projFile!, acc, ct).ConfigureAwait(false);
        }
        else if (hasWs)
        {
            await SyncOneSideAsync(rel, wsFile!, _projectedRoot, isWorkspaceSource: true, wasSynced, prevRecord, acc, ct).ConfigureAwait(false);
        }
        else if (hasProj)
        {
            await SyncOneSideAsync(rel, projFile!, confinedWorkspace, isWorkspaceSource: false, wasSynced, prevRecord, acc, ct).ConfigureAwait(false);
        }
        else if (wasSynced)
        {
            acc.NextTombstones[rel] = acc.NowTicks;
        }
    }

    private static async Task SyncBothSidesAsync(string rel, FileInfo wsFile, FileInfo projFile, SyncAccumulator acc, CancellationToken ct)
    {
        _ = acc.NextTombstones.Remove(rel);
        var wsTicks = wsFile.LastWriteTimeUtc.Ticks;
        var projTicks = projFile.LastWriteTimeUtc.Ticks;
        if (wsTicks == projTicks && wsFile.Length == projFile.Length)
        {
            acc.NextSynced[rel] = new VfsSyncedFileRecord(wsTicks, wsFile.Length);
            return;
        }

        var wsWins = wsTicks >= projTicks;
        var (src, dst) = wsWins ? (wsFile, projFile) : (projFile, wsFile);
        var sameContent = src.Length == dst.Length && await LocalVfsSyncStateHelper.FilesHaveEqualSha256Async(src.FullName, dst.FullName, ct).ConfigureAwait(false);
        if (!sameContent)
        {
            await LocalVfsSyncStateHelper.CopyFileAtomicStreamingAsync(src.FullName, dst.FullName, src.LastWriteTimeUtc, ct).ConfigureAwait(false);
            if (wsWins) { acc.Exported++; } else { acc.Imported++; }
        }

        acc.NextSynced[rel] = new VfsSyncedFileRecord(src.LastWriteTimeUtc.Ticks, src.Length);
    }

    private static async Task SyncOneSideAsync(
        string rel, FileInfo sourceFile, string targetRoot, bool isWorkspaceSource, bool wasSynced, VfsSyncedFileRecord? prevRecord, SyncAccumulator acc, CancellationToken ct)
    {
        var ticks = sourceFile.LastWriteTimeUtc.Ticks;
        var modifiedSinceSync = wasSynced && (ticks > prevRecord!.LastWriteTimeUtcTicks || sourceFile.Length != prevRecord.Length);
        if ((wasSynced && !modifiedSinceSync) || (!wasSynced && acc.NextTombstones.TryGetValue(rel, out var deletedAtTicks) && ticks <= deletedAtTicks))
        {
            LocalVfsSyncStateHelper.DeleteFileIfExists(sourceFile.FullName);
            if (wasSynced) { acc.NextTombstones[rel] = acc.NowTicks; }
            acc.Deleted++;
            return;
        }
        var targetPath = SafeRelativePath.Parse(rel).ResolveUnder(targetRoot);
        PathConfinement.RequireNoLinks(Path.GetDirectoryName(targetPath) ?? targetRoot);
        await LocalVfsSyncStateHelper.CopyFileAtomicStreamingAsync(sourceFile.FullName, targetPath, sourceFile.LastWriteTimeUtc, ct).ConfigureAwait(false);
        if (isWorkspaceSource) { acc.Exported++; } else { acc.Imported++; }
        _ = acc.NextTombstones.Remove(rel);
        acc.NextSynced[rel] = new VfsSyncedFileRecord(ticks, sourceFile.Length);
    }

    private sealed class SyncAccumulator(int skipped, long nowTicks, VfsProjectionSyncState state)
    {
        public Dictionary<string, VfsSyncedFileRecord> NextSynced { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, long> NextTombstones { get; } = new(state.Tombstones, StringComparer.Ordinal);
        public long NowTicks { get; } = nowTicks;
        public int Skipped { get; } = skipped;
        public int Exported;
        public int Imported;
        public int Deleted;
    }
}
