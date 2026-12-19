using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using IntoChat.Mesh;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public interface ICloudVfsBackendResolver
{
    IReadOnlyList<ICloudVfsBackend> Resolve(
        BrainId brainId,
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> configuredSpecs,
        IReadOnlyList<MeshPeerTarget> meshPeers);
}

internal sealed partial class IntoChatCloudVfsEngine(
    BrainId brainId,
    string workspaceRoot,
    long maxStorageBytes,
    IOperations? operations,
    ConfinedDiskCoordinator? coordinator,
    LocalVfsProjectionService? projection,
    ICloudVfsBackendResolver? resolver,
    ILogger logger,
    TimeProvider? clock = null)
{
    private readonly LocalConfinedVfsBackend _local = new(workspaceRoot, maxStorageBytes, operations, coordinator, logger);
    private readonly VfsManifestCatalog _catalog = new(clock);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public LocalConfinedVfsBackend Local => _local;
    public VfsManifestCatalog Catalog => _catalog;
    public string? ProjectedFolder => projection?.ProjectedRoot;

    public void EnsureCanonicalFolders()
    {
        foreach (var root in VfsManifestCatalog.CanonicalRoots)
        {
            _ = Directory.CreateDirectory(_local.ResolvePhysicalPath(root));
        }
    }

    public async Task IndexLocalWorkspaceAsync(CancellationToken ct = default)
    {
        EnsureCanonicalFolders();
        var saved = await _local.StatManifestAsync(brainId.Value, ct).ConfigureAwait(false);
        if (saved is not null)
        {
            _catalog.ImportSnapshot(saved, markRemoteOnlyAsEvicted: true);
        }

        foreach (var file in new DirectoryInfo(_local.WorkspaceRoot).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }))
        {
            ct.ThrowIfCancellationRequested();
            await IndexWorkspaceFileAsync(file, ct).ConfigureAwait(false);
        }
    }

    private async Task IndexWorkspaceFileAsync(FileInfo file, CancellationToken ct)
    {
        var rel = ConfinedDiskStorage.Relative(_local.WorkspaceRoot, file.FullName);
        if (!LocalVfsProjectionService.IsAllowedRelativePath(rel))
        {
            return;
        }

        var vpath = "/" + rel;
        if (_catalog.Get(vpath) is { Kind: ItemKind.File } existing
            && !_catalog.IsLocallyEvicted(vpath)
            && existing.SizeBytes == file.Length
            && existing.ModifiedAtUtc == file.LastWriteTimeUtc)
        {
            return;
        }

        var (sha, chunks) = await IndexFileStreamingAsync(file.FullName, ct).ConfigureAwait(false);
        _ = _catalog.UpsertFile(vpath, file.Length, sha, chunks, file.LastWriteTimeUtc);
    }

    private async Task<(string ContentSha256, VfsChunkRef[] Chunks)> IndexFileStreamingAsync(string fullPath, CancellationToken ct)
    {
        using var fullHasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var refs = new List<VfsChunkRef>();
        var buffer = new byte[VfsManifestCatalog.DefaultChunkSizeBytes];
        long offset = 0;

        await using var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, VfsManifestCatalog.DefaultChunkSizeBytes, useAsync: true);
        while (true)
        {
            var read = await fs.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            fullHasher.AppendData(buffer, 0, read);
            var slice = read == buffer.Length ? buffer : buffer.AsSpan(0, read).ToArray();
            var chunkSha = Convert.ToHexStringLower(SHA256.HashData(slice));
            await _local.PutChunkAsync(chunkSha, slice.AsMemory(0, read), ct).ConfigureAwait(false);
            refs.Add(new VfsChunkRef(chunkSha, offset, read));
            offset += read;
        }

        return (Convert.ToHexStringLower(fullHasher.GetHashAndReset()), [.. refs]);
    }

    public async Task<Item> StatOrVirtualAsync(ItemId id, CancellationToken ct = default)
    {
        try
        {
            return await _local.Storage.Stat(id, ct).ConfigureAwait(false);
        }
        catch (NotFound)
        {
            var rel = TryRelativeFromItemId(id);
            if (rel is not null && _catalog.Get("/" + rel) is { } entry)
            {
                return new Item(id, Path.GetFileName(rel), entry.Kind, entry.Kind == ItemKind.File ? entry.SizeBytes : null, entry.ModifiedAtUtc, ItemFlags.Read | ItemFlags.Write | ItemFlags.Copy | ItemFlags.Move | ItemFlags.Delete, Hash: entry.ContentSha256);
            }

            throw;
        }
    }

    public async Task<Content> ReadOrHydrateAsync(
        ItemId id,
        ByteRange? range,
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> specs,
        IReadOnlyList<MeshPeerTarget> peers,
        CancellationToken ct = default)
    {
        if (range is not null && TryRelativeFromItemId(id) is { } rel)
        {
            var full = _local.ResolvePhysicalPath("/" + rel);
            if (!File.Exists(full) && _catalog.Get("/" + rel, recordAccess: true) is { Kind: ItemKind.File } entry)
            {
                var rangeBytes = await ReadRangeFromBackendsAsync(entry, range.Value, mode, specs, peers, ct).ConfigureAwait(false);
                return new Content(rangeBytes, "application/octet-stream", entry.SizeBytes);
            }
        }

        await HydrateIfMissingAsync(id, mode, specs, peers, ct).ConfigureAwait(false);
        return await _local.Storage.Read(id, range, ct).ConfigureAwait(false);
    }

    public async Task<StorageReadStream> OpenReadOrHydrateAsync(
        ItemId id,
        ByteRange? range,
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> specs,
        IReadOnlyList<MeshPeerTarget> peers,
        CancellationToken ct = default)
    {
        await HydrateIfMissingAsync(id, mode, specs, peers, ct).ConfigureAwait(false);
        return await _local.Storage.OpenRead(id, range, ct).ConfigureAwait(false);
    }

    public async Task ApplyCachePolicyAsync(
        DeviceReplicaPolicy policy,
        long cacheLimitBytes,
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> specs,
        IReadOnlyList<MeshPeerTarget> peers,
        CancellationToken ct = default)
    {
        await IndexLocalWorkspaceAsync(ct).ConfigureAwait(false);
        var remotes = resolver?.Resolve(brainId, mode, specs, peers) ?? [];
        if (remotes.Count > 0)
        {
            _ = await SyncWithBackendsAsync(remotes, backendFilter: null, ct).ConfigureAwait(false);
        }

        foreach (var vpath in _catalog.PlanCacheEviction(policy, cacheLimitBytes))
        {
            _local.EvictPhysicalFileOnly(vpath);
        }

        await _local.PushManifestAsync(_catalog.ExportSnapshot(brainId.Value, _clock.GetUtcNow()), ct).ConfigureAwait(false);
    }

    public async Task<(int SyncedItems, long TransferredBytes)> SyncAllAsync(
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> specs,
        IReadOnlyList<MeshPeerTarget> peers,
        string? backendId,
        CancellationToken ct = default)
    {
        if (projection is not null)
        {
            _ = await projection.SyncBidirectionalAsync(_local.WorkspaceRoot, ct).ConfigureAwait(false);
        }

        await IndexLocalWorkspaceAsync(ct).ConfigureAwait(false);
        var remotes = resolver?.Resolve(brainId, mode, specs, peers) ?? [];
        var result = await SyncWithBackendsAsync(remotes, backendId, ct).ConfigureAwait(false);
        await _local.PushManifestAsync(_catalog.ExportSnapshot(brainId.Value, _clock.GetUtcNow()), ct).ConfigureAwait(false);
        return result;
    }

    private static string? TryRelativeFromItemId(ItemId id)
    {
        try
        {
            var (_, rel) = LocalItemId.Read(id);
            return string.IsNullOrWhiteSpace(rel) ? null : rel;
        }
        catch (StorageException)
        {
            return null;
        }
    }
}
