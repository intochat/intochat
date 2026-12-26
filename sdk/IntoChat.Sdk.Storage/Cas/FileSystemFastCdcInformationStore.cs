using System.Text.Json;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;

namespace IntoChat.Sdk.Storage.Cas;

public sealed class FileSystemFastCdcInformationStore : IFastCdcInformationStore
{
    private readonly string _chunksRoot;
    private readonly string _manifestsRoot;
    private readonly TimeProvider _time;

    public FileSystemFastCdcInformationStore(string rootDirectory, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        var fullRoot = Path.GetFullPath(rootDirectory);
        _chunksRoot = Path.Combine(fullRoot, "chunks");
        _manifestsRoot = Path.Combine(fullRoot, "manifests");
        _time = timeProvider ?? TimeProvider.System;
    }

    public async ValueTask<CasPutResult> PutAsync(
        ReadOnlyMemory<byte> payload,
        string contentType = "application/octet-stream",
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        var slices = FastCdcChunker.Chunk(payload.Span);
        var entries = new InformationChunkEntry[slices.Count];
        var reused = 0;
        var stored = 0;

        for (var i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];
            entries[i] = new InformationChunkEntry(slice.Cid, slice.Offset, slice.Length);
            if (await TryWriteChunkAsync(slice.Cid, payload.Slice(slice.Offset, slice.Length), ct).ConfigureAwait(false))
            {
                stored++;
            }
            else
            {
                reused++;
            }
        }

        var rootCid = InformationManifest.ComputeRootCid(entries);
        var manifest = new InformationManifest(rootCid, payload.Length, contentType, _time.GetUtcNow(), entries);
        await WriteManifestAsync(manifest, ct).ConfigureAwait(false);
        return new CasPutResult(manifest, entries.Length, reused, stored);
    }

    public async ValueTask<InformationManifest?> GetManifestAsync(ShardCid rootCid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var path = ManifestPath(rootCid);
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, FastCdcJsonContext.Default.InformationManifest);
    }

    public ValueTask<bool> HasChunkAsync(ShardCid chunkCid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(File.Exists(ChunkPath(chunkCid)));
    }

    public async ValueTask<byte[]?> ReadAllAsync(ShardCid rootCid, CancellationToken ct = default)
    {
        var manifest = await GetManifestAsync(rootCid, ct).ConfigureAwait(false);
        if (manifest is null)
        {
            return null;
        }

        if (manifest.TotalBytes > int.MaxValue)
        {
            throw new InvalidOperationException("Payload exceeds maximum single-array length.");
        }

        return await ReadRangeFromManifestAsync(manifest, 0, (int)manifest.TotalBytes, ct).ConfigureAwait(false);
    }

    public async ValueTask<byte[]?> ReadRangeAsync(ShardCid rootCid, long offset, int length, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        var manifest = await GetManifestAsync(rootCid, ct).ConfigureAwait(false);
        if (manifest is null)
        {
            return null;
        }

        return await ReadRangeFromManifestAsync(manifest, offset, length, ct).ConfigureAwait(false);
    }

    private async ValueTask<byte[]> ReadRangeFromManifestAsync(
        InformationManifest manifest,
        long offset,
        int length,
        CancellationToken ct)
    {
        if (length == 0 || offset >= manifest.TotalBytes)
        {
            return [];
        }

        var end = Math.Min(manifest.TotalBytes, offset + length);
        var buffer = new byte[end - offset];
        foreach (var chunk in manifest.Chunks)
        {
            var chunkEnd = chunk.Offset + chunk.Length;
            if (chunkEnd <= offset || chunk.Offset >= end)
            {
                continue;
            }

            var bytes = await File.ReadAllBytesAsync(ChunkPath(chunk.Cid), ct).ConfigureAwait(false);
            var copyStart = Math.Max(offset, chunk.Offset);
            var copyEnd = Math.Min(end, chunkEnd);
            var sourceOffset = (int)(copyStart - chunk.Offset);
            var targetOffset = (int)(copyStart - offset);
            Buffer.BlockCopy(bytes, sourceOffset, buffer, targetOffset, (int)(copyEnd - copyStart));
        }

        return buffer;
    }

    private async ValueTask<bool> TryWriteChunkAsync(ShardCid cid, ReadOnlyMemory<byte> slice, CancellationToken ct)
    {
        var path = ChunkPath(cid);
        if (File.Exists(path))
        {
            return false;
        }

        await WriteAtomicAsync(path, slice, ct).ConfigureAwait(false);
        return true;
    }

    private async ValueTask WriteManifestAsync(InformationManifest manifest, CancellationToken ct)
    {
        var path = ManifestPath(manifest.RootCid);
        if (File.Exists(path))
        {
            return;
        }

        var json = JsonSerializer.SerializeToUtf8Bytes(manifest, FastCdcJsonContext.Default.InformationManifest);
        await WriteAtomicAsync(path, json, ct).ConfigureAwait(false);
    }

    private static async ValueTask WriteAtomicAsync(string targetPath, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $"{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, useAsync: true))
            {
                await stream.WriteAsync(data, ct).ConfigureAwait(false);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private string ChunkPath(ShardCid cid) => Path.Combine(_chunksRoot, cid.Value[..2], $"{cid.Value}.bin");

    private string ManifestPath(ShardCid cid) => Path.Combine(_manifestsRoot, cid.Value[..2], $"{cid.Value}.json");
}
