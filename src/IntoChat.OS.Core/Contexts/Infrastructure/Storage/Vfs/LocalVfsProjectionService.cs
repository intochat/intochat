using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.LocalDisk;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed record VfsProjectionReport(
    string ProjectedFolder,
    int ExportedToUserFolderCount,
    int ImportedFromUserFolderCount,
    int SkippedSecretOrHiddenCount,
    int DeletedCount = 0);

internal sealed record VfsSyncedFileRecord(long LastWriteTimeUtcTicks, long Length);

internal sealed class VfsProjectionSyncState
{
    public Dictionary<string, VfsSyncedFileRecord> SyncedFiles { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> Tombstones { get; set; } = new(StringComparer.Ordinal);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(VfsSyncedFileRecord))]
[JsonSerializable(typeof(VfsProjectionSyncState))]
internal sealed partial class VfsProjectionSyncJsonContext : JsonSerializerContext;

public sealed class LocalVfsProjectionService
{
    public const string DefaultFolderName = "IntoChat Cloud";
    private const string SyncStateFileName = ".intochat-vfs-sync.json";
    private const int StreamBufferSize = 81920;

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

        var statePath = Path.Combine(confinedWorkspace, SyncStateFileName);
        var state = await LoadSyncStateAsync(statePath, ct).ConfigureAwait(false);

        var (wsFiles, wsSkipped) = ScanAllowedFiles(confinedWorkspace, ct);
        var (projFiles, projSkipped) = ScanAllowedFiles(_projectedRoot, ct);

        var exported = 0;
        var imported = 0;
        var skipped = wsSkipped + projSkipped;
        var deleted = 0;

        var nextSynced = new Dictionary<string, VfsSyncedFileRecord>(StringComparer.Ordinal);
        var nextTombstones = new Dictionary<string, long>(state.Tombstones, StringComparer.Ordinal);
        var nowTicks = DateTime.UtcNow.Ticks;

        var allPaths = new HashSet<string>(wsFiles.Keys, StringComparer.Ordinal);
        allPaths.UnionWith(projFiles.Keys);
        allPaths.UnionWith(state.SyncedFiles.Keys);

        foreach (var rel in allPaths)
        {
            ct.ThrowIfCancellationRequested();
            var hasWs = wsFiles.TryGetValue(rel, out var wsFile);
            var hasProj = projFiles.TryGetValue(rel, out var projFile);
            var wasSynced = state.SyncedFiles.TryGetValue(rel, out var prevRecord);

            if (hasWs && hasProj)
            {
                nextTombstones.Remove(rel);
                var wsTicks = wsFile!.LastWriteTimeUtc.Ticks;
                var projTicks = projFile!.LastWriteTimeUtc.Ticks;

                if (wsTicks == projTicks && wsFile.Length == projFile.Length)
                {
                    nextSynced[rel] = new VfsSyncedFileRecord(wsTicks, wsFile.Length);
                    continue;
                }

                var wsWins = wsTicks >= projTicks;
                var src = wsWins ? wsFile : projFile;
                var dst = wsWins ? projFile : wsFile;

                var sameContent = src.Length == dst.Length
                    && await FilesHaveEqualSha256Async(src.FullName, dst.FullName, ct).ConfigureAwait(false);
                if (!sameContent)
                {
                    await CopyFileAtomicStreamingAsync(src.FullName, dst.FullName, src.LastWriteTimeUtc, ct).ConfigureAwait(false);
                    if (wsWins) { exported++; } else { imported++; }
                }

                nextSynced[rel] = new VfsSyncedFileRecord(src.LastWriteTimeUtc.Ticks, src.Length);
            }
            else if (hasWs)
            {
                var wsTicks = wsFile!.LastWriteTimeUtc.Ticks;
                var wsModifiedSinceSync = wasSynced && (wsTicks > prevRecord!.LastWriteTimeUtcTicks || wsFile.Length != prevRecord.Length);

                if (wasSynced && !wsModifiedSinceSync)
                {
                    DeleteFileIfExists(wsFile.FullName);
                    nextTombstones[rel] = nowTicks;
                    deleted++;
                }
                else if (!wasSynced && nextTombstones.TryGetValue(rel, out var deletedAtTicks) && wsTicks <= deletedAtTicks)
                {
                    DeleteFileIfExists(wsFile.FullName);
                    deleted++;
                }
                else
                {
                    var targetPath = SafeRelativePath.Parse(rel).ResolveUnder(_projectedRoot);
                    PathConfinement.RequireNoLinks(Path.GetDirectoryName(targetPath) ?? _projectedRoot);
                    await CopyFileAtomicStreamingAsync(wsFile.FullName, targetPath, wsFile.LastWriteTimeUtc, ct).ConfigureAwait(false);
                    exported++;
                    nextTombstones.Remove(rel);
                    nextSynced[rel] = new VfsSyncedFileRecord(wsTicks, wsFile.Length);
                }
            }
            else if (hasProj)
            {
                var projTicks = projFile!.LastWriteTimeUtc.Ticks;
                var projModifiedSinceSync = wasSynced && (projTicks > prevRecord!.LastWriteTimeUtcTicks || projFile.Length != prevRecord.Length);

                if (wasSynced && !projModifiedSinceSync)
                {
                    DeleteFileIfExists(projFile.FullName);
                    nextTombstones[rel] = nowTicks;
                    deleted++;
                }
                else if (!wasSynced && nextTombstones.TryGetValue(rel, out var deletedAtTicks) && projTicks <= deletedAtTicks)
                {
                    DeleteFileIfExists(projFile.FullName);
                    deleted++;
                }
                else
                {
                    var targetPath = SafeRelativePath.Parse(rel).ResolveUnder(confinedWorkspace);
                    PathConfinement.RequireNoLinks(Path.GetDirectoryName(targetPath) ?? confinedWorkspace);
                    await CopyFileAtomicStreamingAsync(projFile.FullName, targetPath, projFile.LastWriteTimeUtc, ct).ConfigureAwait(false);
                    imported++;
                    nextTombstones.Remove(rel);
                    nextSynced[rel] = new VfsSyncedFileRecord(projTicks, projFile.Length);
                }
            }
            else if (wasSynced)
            {
                nextTombstones[rel] = nowTicks;
            }
        }

        await SaveSyncStateAsync(statePath, new VfsProjectionSyncState
        {
            SyncedFiles = nextSynced,
            Tombstones = nextTombstones,
        }, ct).ConfigureAwait(false);

        return new VfsProjectionReport(_projectedRoot, exported, imported, skipped, deleted);
    }

    private static (Dictionary<string, FileInfo> Files, int Skipped) ScanAllowedFiles(string root, CancellationToken ct)
    {
        var files = new Dictionary<string, FileInfo>(StringComparer.Ordinal);
        var skipped = 0;
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true,
        }))
        {
            ct.ThrowIfCancellationRequested();
            var rel = ConfinedDiskStorage.Relative(root, file.FullName);
            if (string.Equals(rel, SyncStateFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!IsAllowedRelativePath(rel))
            {
                skipped++;
                continue;
            }

            files[rel] = file;
        }

        return (files, skipped);
    }

    private static async Task<bool> FilesHaveEqualSha256Async(string leftPath, string rightPath, CancellationToken ct)
    {
        var leftHash = await ComputeFileSha256Async(leftPath, ct).ConfigureAwait(false);
        var rightHash = await ComputeFileSha256Async(rightPath, ct).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(leftHash, rightHash);
    }

    internal static async Task<byte[]> ComputeFileSha256Async(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: StreamBufferSize,
            useAsync: true);
        return await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
    }

    private static async Task CopyFileAtomicStreamingAsync(
        string sourcePath,
        string targetPath,
        DateTime lastWriteTimeUtc,
        CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var stage = targetPath + "." + Guid.NewGuid().ToString("N")[..8] + ConfinedDiskStorage.PartialSuffix;
        try
        {
            await using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, StreamBufferSize, useAsync: true))
            await using (var dst = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, StreamBufferSize, useAsync: true))
            {
                await src.CopyToAsync(dst, StreamBufferSize, ct).ConfigureAwait(false);
            }

            File.Move(stage, targetPath, overwrite: true);
            File.SetLastWriteTimeUtc(targetPath, lastWriteTimeUtc);
        }
        catch
        {
            DeleteFileIfExists(stage);
            throw;
        }
    }

    private static void DeleteFileIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static async Task<VfsProjectionSyncState> LoadSyncStateAsync(string statePath, CancellationToken ct)
    {
        if (!File.Exists(statePath))
        {
            return new VfsProjectionSyncState();
        }

        try
        {
            await using var stream = new FileStream(statePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true);
            var loaded = await JsonSerializer.DeserializeAsync(stream, VfsProjectionSyncJsonContext.Default.VfsProjectionSyncState, ct).ConfigureAwait(false);
            return loaded ?? new VfsProjectionSyncState();
        }
        catch (JsonException)
        {
            return new VfsProjectionSyncState();
        }
        catch (IOException)
        {
            return new VfsProjectionSyncState();
        }
    }

    private static async Task SaveSyncStateAsync(string statePath, VfsProjectionSyncState state, CancellationToken ct)
    {
        var stage = statePath + "." + Guid.NewGuid().ToString("N")[..8] + ConfinedDiskStorage.PartialSuffix;
        try
        {
            await using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, state, VfsProjectionSyncJsonContext.Default.VfsProjectionSyncState, ct).ConfigureAwait(false);
            }

            File.Move(stage, statePath, overwrite: true);
        }
        catch
        {
            DeleteFileIfExists(stage);
            throw;
        }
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
