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

            var vpath = "/" + rel;
            if (_catalog.Get(vpath) is { Kind: ItemKind.File } existing
                && !_catalog.IsLocallyEvicted(vpath)
                && existing.SizeBytes == file.Length
                && existing.ModifiedAtUtc == file.LastWriteTimeUtc)
            {
                continue;
            }

            var (sha, chunks) = await IndexFileStreamingAsync(file.FullName, ct).ConfigureAwait(false);
            _catalog.UpsertFile(vpath, file.Length, sha, chunks, file.LastWriteTimeUtc);
        }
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
            if (read == 0) { break; }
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

            var remoteManifest = await backend.StatManifestAsync(brainId.Value, ct).ConfigureAwait(false);
            var remoteChunkCids = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            if (remoteManifest is not null)
            {
                foreach (var remoteEntry in remoteManifest.Entries)
                {
                    foreach (var rc in remoteEntry.Chunks)
                    {
                        remoteChunkCids[rc.ChunkSha256] = rc.CipherCid;
                    }
                }
            }

            var updatedEntries = new List<VfsEntryManifest>(snapshot.Entries.Length);
            var catalogUpdated = false;
            foreach (var entry in snapshot.Entries)
            {
                if (entry.Kind != ItemKind.File)
                {
                    updatedEntries.Add(entry);
                    continue;
                }

                var updatedChunks = new VfsChunkRef[entry.Chunks.Length];
                var entryChanged = false;
                for (var i = 0; i < entry.Chunks.Length; i++)
                {
                    var chunk = entry.Chunks[i];
                    if (remoteChunkCids.TryGetValue(chunk.ChunkSha256, out var existingCid))
                    {
                        if (!string.IsNullOrWhiteSpace(existingCid) && chunk.CipherCid is null)
                        {
                            updatedChunks[i] = chunk with { CipherCid = existingCid };
                            entryChanged = true;
                        }
                        else
                        {
                            updatedChunks[i] = chunk;
                        }
                        continue;
                    }

                    var bytes = await _local.GetChunkAsync(chunk.ChunkSha256, range: null, ct).ConfigureAwait(false);
                    if (bytes is not null)
                    {
                        var cid = await backend.PutChunkWithCidAsync(chunk.ChunkSha256, bytes, ct).ConfigureAwait(false);
                        transferred += bytes.LongLength;
                        remoteChunkCids[chunk.ChunkSha256] = cid;
                        if (!string.IsNullOrWhiteSpace(cid) && !string.Equals(chunk.CipherCid, cid, StringComparison.Ordinal))
                        {
                            updatedChunks[i] = chunk with { CipherCid = cid };
                            entryChanged = true;
                        }
                        else
                        {
                            updatedChunks[i] = chunk;
                        }
                    }
                    else
                    {
                        updatedChunks[i] = chunk;
                    }
                }

                if (entryChanged)
                {
                    var updated = entry with { Chunks = updatedChunks };
                    updatedEntries.Add(updated);
                    _catalog.UpsertFile(updated.VirtualPath, updated.SizeBytes, updated.ContentSha256, updated.Chunks, updated.ModifiedAtUtc);
                    catalogUpdated = true;
                }
                else
                {
                    updatedEntries.Add(entry);
                }

                syncedItems++;
            }

            if (catalogUpdated)
            {
                snapshot = snapshot with { Entries = [.. updatedEntries] };
            }

            await backend.PushManifestAsync(snapshot, ct).ConfigureAwait(false);
            if (remoteManifest is not null) { _catalog.ImportSnapshot(remoteManifest, markRemoteOnlyAsEvicted: true); }
        }

        return (syncedItems, transferred);
    }

    private async Task<byte[]> ReadRangeFromBackendsAsync(
        VfsEntryManifest entry,
        ByteRange range,
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> specs,
        IReadOnlyList<MeshPeerTarget> peers,
        CancellationToken ct)
    {
        var remotes = resolver?.Resolve(brainId, mode, specs, peers) ?? [];
        var start = Math.Max(0, range.Offset);
        var endExclusive = range.Length is { } len ? Math.Min(entry.SizeBytes, start + len) : entry.SizeBytes;
        if (start >= endExclusive) { return []; }

        using var ms = new MemoryStream((int)Math.Min(int.MaxValue, endExclusive - start));
        foreach (var chunk in entry.Chunks)
        {
            var chunkEnd = chunk.Offset + chunk.Length;
            if (chunkEnd <= start || chunk.Offset >= endExclusive) { continue; }

            var slice = await FetchChunkAsync(chunk, remotes, ct).ConfigureAwait(false)
                ?? throw new NotFound(new ItemId(entry.VirtualPath));
            var sliceStart = (int)Math.Max(0, start - chunk.Offset);
            var sliceEnd = (int)Math.Min(slice.Length, endExclusive - chunk.Offset);
            if (sliceEnd > sliceStart)
            {
                ms.Write(slice, sliceStart, sliceEnd - sliceStart);
            }
        }

        return ms.ToArray();
    }

    private async Task<byte[]> ReassembleFromBackendsAsync(VfsEntryManifest entry, IntoChatCloudMode mode, IReadOnlyList<CloudStorageBackendSpec> specs, IReadOnlyList<MeshPeerTarget> peers, CancellationToken ct)
    {
        var remotes = resolver?.Resolve(brainId, mode, specs, peers) ?? [];
        using var ms = new MemoryStream((int)Math.Min(int.MaxValue, entry.SizeBytes));
        foreach (var chunk in entry.Chunks)
        {
            var slice = await FetchChunkAsync(chunk, remotes, ct).ConfigureAwait(false)
                ?? throw new NotFound(new ItemId(entry.VirtualPath));
            ms.Write(slice, 0, slice.Length);
        }

        return ms.ToArray();
    }

    private async Task<byte[]?> FetchChunkAsync(VfsChunkRef chunk, IReadOnlyList<ICloudVfsBackend> remotes, CancellationToken ct)
    {
        foreach (var backend in remotes)
        {
            var slice = await backend.GetChunkAsync(chunk.ChunkSha256, range: null, cipherCid: chunk.CipherCid, ct).ConfigureAwait(false);
            if (slice is not null)
            {
                await _local.PutChunkAsync(chunk.ChunkSha256, slice, ct).ConfigureAwait(false);
                return slice;
            }
        }

        return await _local.GetChunkAsync(chunk.ChunkSha256, range: null, ct).ConfigureAwait(false);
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
