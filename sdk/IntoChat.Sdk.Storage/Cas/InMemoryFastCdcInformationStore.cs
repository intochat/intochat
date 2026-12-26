using System.Collections.Concurrent;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;

namespace IntoChat.Sdk.Storage.Cas;

public sealed class InMemoryFastCdcInformationStore(TimeProvider? timeProvider = null) : IFastCdcInformationStore
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, byte[]> _chunks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, InformationManifest> _manifests = new(StringComparer.Ordinal);

    public ValueTask<CasPutResult> PutAsync(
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
            if (_chunks.TryAdd(slice.Cid.Value, payload.Slice(slice.Offset, slice.Length).ToArray()))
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
        _manifests.TryAdd(rootCid.Value, manifest);
        return ValueTask.FromResult(new CasPutResult(manifest, entries.Length, reused, stored));
    }

    public ValueTask<InformationManifest?> GetManifestAsync(ShardCid rootCid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_manifests.GetValueOrDefault(rootCid.Value));
    }

    public ValueTask<bool> HasChunkAsync(ShardCid chunkCid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_chunks.ContainsKey(chunkCid.Value));
    }

    public ValueTask<byte[]?> ReadAllAsync(ShardCid rootCid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_manifests.TryGetValue(rootCid.Value, out var manifest))
        {
            return ValueTask.FromResult<byte[]?>(null);
        }

        if (manifest.TotalBytes > int.MaxValue)
        {
            throw new InvalidOperationException("Payload exceeds maximum single-array length.");
        }

        return ReadRangeAsync(rootCid, 0, (int)manifest.TotalBytes, ct);
    }

    public ValueTask<byte[]?> ReadRangeAsync(ShardCid rootCid, long offset, int length, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        if (!_manifests.TryGetValue(rootCid.Value, out var manifest))
        {
            return ValueTask.FromResult<byte[]?>(null);
        }

        if (length == 0 || offset >= manifest.TotalBytes)
        {
            return ValueTask.FromResult<byte[]?>([]);
        }

        var end = Math.Min(manifest.TotalBytes, offset + length);
        var buffer = new byte[end - offset];
        CopyOverlappingChunks(manifest.Chunks, offset, end, buffer);
        return ValueTask.FromResult<byte[]?>(buffer);
    }

    private void CopyOverlappingChunks(InformationChunkEntry[] chunks, long offset, long end, byte[] destination)
    {
        foreach (var chunk in chunks)
        {
            var chunkEnd = chunk.Offset + chunk.Length;
            if (chunkEnd <= offset || chunk.Offset >= end)
            {
                continue;
            }

            if (!_chunks.TryGetValue(chunk.Cid.Value, out var bytes))
            {
                throw new InvalidOperationException($"Missing CAS chunk '{chunk.Cid.Value}'.");
            }

            var copyStart = Math.Max(offset, chunk.Offset);
            var copyEnd = Math.Min(end, chunkEnd);
            var sourceOffset = (int)(copyStart - chunk.Offset);
            var targetOffset = (int)(copyStart - offset);
            Buffer.BlockCopy(bytes, sourceOffset, destination, targetOffset, (int)(copyEnd - copyStart));
        }
    }
}
