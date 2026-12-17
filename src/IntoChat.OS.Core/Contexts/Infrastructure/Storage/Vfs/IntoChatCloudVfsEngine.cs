using DigitalBrain;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using IntoChat.Mesh;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public interface ICloudVfsBackendResolver
{
    IReadOnlyList<ICloudVfsBackend> Resolve(BrainId brainId, IntoChatCloudMode mode, IReadOnlyList<CloudStorageBackendSpec> configuredSpecs, IReadOnlyList<MeshPeerTarget> meshPeers);
}

internal sealed class IntoChatCloudVfsEngine(
    BrainId brainId,
    string workspaceRoot,
    long maxStorageBytes,
    IOperations? operations,
    ConfinedDiskCoordinator? coordinator,
    LocalVfsProjectionService? projection,
    ICloudVfsBackendResolver? resolver,
    ILogger logger)
{
    private readonly LocalConfinedVfsBackend _local = new(workspaceRoot, maxStorageBytes, operations, coordinator, logger);
    private readonly VfsManifestCatalog _catalog = new();

    public LocalConfinedVfsBackend Local => _local;
    public VfsManifestCatalog Catalog => _catalog;
    public string? ProjectedFolder => projection?.ProjectedRoot;

    public void EnsureCanonicalFolders()
    {
        foreach (var root in VfsManifestCatalog.CanonicalRoots)
        {
            Directory.CreateDirectory(_local.ResolvePhysicalPath(root));
        }
    }

    public async Task IndexLocalWorkspaceAsync(CancellationToken ct = default)
    {
        EnsureCanonicalFolders();
        var saved = await _local.StatManifestAsync(brainId.Value, ct).ConfigureAwait(false);
        if (saved is not null) { _catalog.ImportSnapshot(saved, markRemoteOnlyAsEvicted: true); }

        foreach (var file in new DirectoryInfo(_local.WorkspaceRoot).EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true,
        }))
        {
            ct.ThrowIfCancellationRequested();
            var rel = ConfinedDiskStorage.Relative(_local.WorkspaceRoot, file.FullName);
            if (!LocalVfsProjectionService.IsAllowedRelativePath(rel)) { continue; }

            var bytes = await File.ReadAllBytesAsync(file.FullName, ct).ConfigureAwait(false);
            var (sha, chunks, slices) = VfsManifestCatalog.IndexContent(bytes);
            foreach (var (cSha, data) in slices) { await _local.PutChunkAsync(cSha, data, ct).ConfigureAwait(false); }
            _catalog.UpsertFile("/" + rel, bytes.LongLength, sha, chunks, file.LastWriteTimeUtc);
        }
    }

    public async Task<Item> StatOrVirtualAsync(ItemId id, CancellationToken ct = default)
    {
        try { return await _local.Storage.Stat(id, ct).ConfigureAwait(false); }
        catch (NotFound)
        {
            var rel = TryRelativeFromItemId(id);
            if (rel is not null && _catalog.Get("/" + rel) is { } entry)
            {
                return new Item(
                    id,
                    Path.GetFileName(rel),
                    entry.Kind,
                    entry.Kind == ItemKind.File ? entry.SizeBytes : null,
                    entry.ModifiedAtUtc,
                    ItemFlags.Read | ItemFlags.Write | ItemFlags.Copy | ItemFlags.Move | ItemFlags.Delete,
                    Hash: entry.ContentSha256);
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
        if (remotes.Count > 0) { _ = await SyncWithBackendsAsync(remotes, backendFilter: null, ct).ConfigureAwait(false); }
        foreach (var vpath in _catalog.PlanCacheEviction(policy, cacheLimitBytes)) { _local.EvictPhysicalFileOnly(vpath); }
        await _local.PushManifestAsync(_catalog.ExportSnapshot(brainId.Value, DateTimeOffset.UtcNow), ct).ConfigureAwait(false);
    }

    public async Task<(int SyncedItems, long TransferredBytes)> SyncAllAsync(
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> specs,
        IReadOnlyList<MeshPeerTarget> peers,
        string? backendId,
        CancellationToken ct = default)
    {
        if (projection is not null) { _ = await projection.SyncBidirectionalAsync(_local.WorkspaceRoot, ct).ConfigureAwait(false); }
        await IndexLocalWorkspaceAsync(ct).ConfigureAwait(false);
        var remotes = resolver?.Resolve(brainId, mode, specs, peers) ?? [];
        var result = await SyncWithBackendsAsync(remotes, backendId, ct).ConfigureAwait(false);
        await _local.PushManifestAsync(_catalog.ExportSnapshot(brainId.Value, DateTimeOffset.UtcNow), ct).ConfigureAwait(false);
        return result;
    }

    private async Task HydrateIfMissingAsync(ItemId id, IntoChatCloudMode mode, IReadOnlyList<CloudStorageBackendSpec> specs, IReadOnlyList<MeshPeerTarget> peers, CancellationToken ct)
    {
        if (TryRelativeFromItemId(id) is not { } rel) { return; }
        var full = _local.ResolvePhysicalPath("/" + rel);
        if (!File.Exists(full) && _catalog.Get("/" + rel, recordAccess: true) is { Kind: ItemKind.File } entry)
        {
            var hydrated = await ReassembleFromBackendsAsync(entry, mode, specs, peers, ct).ConfigureAwait(false);
            await _local.HydratePhysicalFileAsync(entry.VirtualPath, hydrated, ct).ConfigureAwait(false);
            _catalog.MarkHydrated(entry.VirtualPath);
        }
        else
        {
            _ = _catalog.Get("/" + rel, recordAccess: true);
        }
    }

    private async Task<(int SyncedItems, long TransferredBytes)> SyncWithBackendsAsync(IReadOnlyList<ICloudVfsBackend> remotes, string? backendFilter, CancellationToken ct)
    {
        var snapshot = _catalog.ExportSnapshot(brainId.Value, DateTimeOffset.UtcNow);
        var syncedItems = 0;
        long transferred = 0;

        foreach (var backend in remotes)
        {
            if (!string.IsNullOrWhiteSpace(backendFilter) && !string.Equals(backend.BackendId, backendFilter, StringComparison.OrdinalIgnoreCase)) { continue; }
            foreach (var entry in snapshot.Entries.Where(static e => e.Kind == ItemKind.File))
            {
                foreach (var chunk in entry.Chunks)
                {
                    var bytes = await _local.GetChunkAsync(chunk.ChunkSha256, range: null, ct).ConfigureAwait(false);
                    if (bytes is not null)
                    {
                        await backend.PutChunkAsync(chunk.ChunkSha256, bytes, ct).ConfigureAwait(false);
                        transferred += bytes.LongLength;
                    }
                }

                syncedItems++;
            }

            await backend.PushManifestAsync(snapshot, ct).ConfigureAwait(false);
            var remoteManifest = await backend.StatManifestAsync(brainId.Value, ct).ConfigureAwait(false);
            if (remoteManifest is not null) { _catalog.ImportSnapshot(remoteManifest, markRemoteOnlyAsEvicted: true); }
        }

        return (syncedItems, transferred);
    }

    private async Task<byte[]> ReassembleFromBackendsAsync(VfsEntryManifest entry, IntoChatCloudMode mode, IReadOnlyList<CloudStorageBackendSpec> specs, IReadOnlyList<MeshPeerTarget> peers, CancellationToken ct)
    {
        var remotes = resolver?.Resolve(brainId, mode, specs, peers) ?? [];
        using var ms = new MemoryStream((int)Math.Min(int.MaxValue, entry.SizeBytes));
        foreach (var chunk in entry.Chunks)
        {
            byte[]? slice = null;
            foreach (var backend in remotes)
            {
                slice = await backend.GetChunkAsync(chunk.ChunkSha256, range: null, ct).ConfigureAwait(false);
                if (slice is not null)
                {
                    await _local.PutChunkAsync(chunk.ChunkSha256, slice, ct).ConfigureAwait(false);
                    break;
                }
            }

            slice ??= await _local.GetChunkAsync(chunk.ChunkSha256, range: null, ct).ConfigureAwait(false)
                ?? throw new NotFound(new ItemId(entry.VirtualPath));
            ms.Write(slice, 0, slice.Length);
        }

        return ms.ToArray();
    }

    private static string? TryRelativeFromItemId(ItemId id)
    {
        try
        {
            var (_, rel) = LocalItemId.Read(id);
            return string.IsNullOrWhiteSpace(rel) ? null : rel;
        }
        catch (StorageException) { return null; }
    }
}
