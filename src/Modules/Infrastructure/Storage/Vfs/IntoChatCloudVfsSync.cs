using DigitalBrain.Capabilities.Storage;
using IntoChat.Mesh;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

internal sealed partial class IntoChatCloudVfsEngine
{
    private async Task HydrateIfMissingAsync(ItemId id, IntoChatCloudMode mode, IReadOnlyList<CloudStorageBackendSpec> specs, IReadOnlyList<MeshPeerTarget> peers, CancellationToken ct)
    {
        if (TryRelativeFromItemId(id) is not { } rel)
        {
            return;
        }

        var full = _local.ResolvePhysicalPath("/" + rel);
        if (!File.Exists(full) && _catalog.Get("/" + rel, recordAccess: true) is { Kind: ItemKind.File } entry)
        {
            var hydrated = await ReassembleFromBackendsAsync(entry, mode, specs, peers, ct).ConfigureAwait(false);
            await _local.HydratePhysicalFileAsync(entry.VirtualPath, hydrated, ct).ConfigureAwait(false);
            _catalog.MarkHydrated(entry.VirtualPath);
            return;
        }

        _ = _catalog.Get("/" + rel, recordAccess: true);
    }

    private async Task<(int SyncedItems, long TransferredBytes)> SyncWithBackendsAsync(
        IReadOnlyList<ICloudVfsBackend> remotes,
        string? backendFilter,
        CancellationToken ct)
    {
        var snapshot = _catalog.ExportSnapshot(brainId.Value, _clock.GetUtcNow());
        var syncedItems = 0;
        long transferred = 0;

        foreach (var backend in remotes)
        {
            if (!string.IsNullOrWhiteSpace(backendFilter) && !string.Equals(backend.BackendId, backendFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            (snapshot, var items, var bytes) = await SyncSingleBackendAsync(backend, snapshot, ct).ConfigureAwait(false);
            syncedItems += items;
            transferred += bytes;
        }

        return (syncedItems, transferred);
    }

    private async Task<(VfsCatalogManifest Snapshot, int SyncedItems, long TransferredBytes)> SyncSingleBackendAsync(
        ICloudVfsBackend backend, VfsCatalogManifest snapshot, CancellationToken ct)
    {
        var remoteManifest = await backend.StatManifestAsync(brainId.Value, ct).ConfigureAwait(false);
        var remoteChunkCids = CollectRemoteChunkCids(remoteManifest);
        var updatedEntries = new List<VfsEntryManifest>(snapshot.Entries.Length);
        var catalogUpdated = false;
        var syncedItems = 0;
        long transferred = 0;
        foreach (var entry in snapshot.Entries)
        {
            if (entry.Kind != ItemKind.File) { updatedEntries.Add(entry); continue; }
            var (updatedEntry, entryChanged, bytes) = await SyncFileEntryAsync(backend, entry, remoteChunkCids, ct).ConfigureAwait(false);
            transferred += bytes;
            syncedItems++;
            updatedEntries.Add(updatedEntry);
            if (!entryChanged) { continue; }
            _ = _catalog.UpsertFile(updatedEntry.VirtualPath, updatedEntry.SizeBytes, updatedEntry.ContentSha256, updatedEntry.Chunks, updatedEntry.ModifiedAtUtc);
            catalogUpdated = true;
        }
        if (catalogUpdated) { snapshot = snapshot with { Entries = [.. updatedEntries] }; }
        await backend.PushManifestAsync(snapshot, ct).ConfigureAwait(false);
        if (remoteManifest is not null) { _catalog.ImportSnapshot(remoteManifest, markRemoteOnlyAsEvicted: true); }
        return (snapshot, syncedItems, transferred);
    }

    private async Task<(VfsEntryManifest Entry, bool Changed, long TransferredBytes)> SyncFileEntryAsync(
        ICloudVfsBackend backend,
        VfsEntryManifest entry,
        Dictionary<string, string?> remoteChunkCids,
        CancellationToken ct)
    {
        var updatedChunks = new VfsChunkRef[entry.Chunks.Length];
        var entryChanged = false;
        long transferred = 0;

        for (var i = 0; i < entry.Chunks.Length; i++)
        {
            var chunk = entry.Chunks[i];
            if (remoteChunkCids.TryGetValue(chunk.ChunkSha256, out var existingCid))
            {
                var linked = !string.IsNullOrWhiteSpace(existingCid) && chunk.CipherCid is null;
                updatedChunks[i] = linked ? chunk with { CipherCid = existingCid } : chunk;
                entryChanged |= linked;
                continue;
            }

            var (updatedChunk, chunkChanged, bytes) = await UploadMissingChunkAsync(backend, chunk, remoteChunkCids, ct).ConfigureAwait(false);
            updatedChunks[i] = updatedChunk;
            entryChanged |= chunkChanged;
            transferred += bytes;
        }

        return (entryChanged ? entry with { Chunks = updatedChunks } : entry, entryChanged, transferred);
    }

    private async Task<(VfsChunkRef Chunk, bool Changed, long Bytes)> UploadMissingChunkAsync(
        ICloudVfsBackend backend,
        VfsChunkRef chunk,
        Dictionary<string, string?> remoteChunkCids,
        CancellationToken ct)
    {
        var bytes = await _local.GetChunkAsync(chunk.ChunkSha256, range: null, ct).ConfigureAwait(false);
        if (bytes is null)
        {
            return (chunk, false, 0);
        }

        var cid = await backend.PutChunkWithCidAsync(chunk.ChunkSha256, bytes, ct).ConfigureAwait(false);
        remoteChunkCids[chunk.ChunkSha256] = cid;
        if (!string.IsNullOrWhiteSpace(cid) && !string.Equals(chunk.CipherCid, cid, StringComparison.Ordinal))
        {
            return (chunk with { CipherCid = cid }, true, bytes.LongLength);
        }

        return (chunk, false, bytes.LongLength);
    }

    private static Dictionary<string, string?> CollectRemoteChunkCids(VfsCatalogManifest? remoteManifest)
    {
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (remoteManifest is null)
        {
            return map;
        }

        foreach (var remoteEntry in remoteManifest.Entries)
        {
            foreach (var rc in remoteEntry.Chunks)
            {
                map[rc.ChunkSha256] = rc.CipherCid;
            }
        }

        return map;
    }

    private async Task<byte[]> ReadRangeFromBackendsAsync(
        VfsEntryManifest entry, ByteRange range, IntoChatCloudMode mode, IReadOnlyList<CloudStorageBackendSpec> specs, IReadOnlyList<MeshPeerTarget> peers, CancellationToken ct)
    {
        var remotes = resolver?.Resolve(brainId, mode, specs, peers) ?? [];
        var start = Math.Max(0, range.Offset);
        var endExclusive = range.Length is { } len ? Math.Min(entry.SizeBytes, start + len) : entry.SizeBytes;
        if (start >= endExclusive) { return []; }
        using var ms = new MemoryStream((int)Math.Min(int.MaxValue, endExclusive - start));
        foreach (var chunk in entry.Chunks)
        {
            if (chunk.Offset + chunk.Length <= start || chunk.Offset >= endExclusive) { continue; }
            var slice = await FetchChunkAsync(chunk, remotes, ct).ConfigureAwait(false) ?? throw new NotFound(new ItemId(entry.VirtualPath));
            var sliceStart = (int)Math.Max(0, start - chunk.Offset);
            var sliceEnd = (int)Math.Min(slice.Length, endExclusive - chunk.Offset);
            if (sliceEnd > sliceStart) { ms.Write(slice, sliceStart, sliceEnd - sliceStart); }
        }
        return ms.ToArray();
    }

    private async Task<byte[]> ReassembleFromBackendsAsync(
        VfsEntryManifest entry,
        IntoChatCloudMode mode,
        IReadOnlyList<CloudStorageBackendSpec> specs,
        IReadOnlyList<MeshPeerTarget> peers,
        CancellationToken ct)
    {
        var remotes = resolver?.Resolve(brainId, mode, specs, peers) ?? [];
        using var ms = new MemoryStream((int)Math.Min(int.MaxValue, entry.SizeBytes));
        foreach (var chunk in entry.Chunks)
        {
            var slice = await FetchChunkAsync(chunk, remotes, ct).ConfigureAwait(false) ?? throw new NotFound(new ItemId(entry.VirtualPath));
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
}
