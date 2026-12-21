using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace DigitalBrain.Information;

public static class ContentDefinedChunker
{
    public const int DefaultMinChunkBytes = 8 * 1024;
    public const int DefaultAverageChunkBytes = 32 * 1024;
    public const int DefaultMaxChunkBytes = 128 * 1024;

    private static readonly ulong[] RollingGearTable = CreateDeterministicGearTable();

    public static IReadOnlyList<(int ByteOffset, int ByteLength)> PartitionIntoChunks(
        ReadOnlySpan<byte> data,
        int minChunkBytes = DefaultMinChunkBytes,
        int averageChunkBytes = DefaultAverageChunkBytes,
        int maxChunkBytes = DefaultMaxChunkBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(minChunkBytes, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(averageChunkBytes, minChunkBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChunkBytes, averageChunkBytes);
        if (data.IsEmpty) { return [(0, 0)]; }

        var (normalMask, relaxedMask) = ComputeCutMasks(averageChunkBytes);
        var chunks = new List<(int ByteOffset, int ByteLength)>(Math.Max(1, (data.Length / averageChunkBytes) + 2));
        var offset = 0;
        while (offset < data.Length)
        {
            var length = FindNextBoundary(data, offset, minChunkBytes, averageChunkBytes, maxChunkBytes, normalMask, relaxedMask);
            chunks.Add((offset, length));
            offset += length;
        }

        return chunks;
    }

    private static (ulong NormalMask, ulong RelaxedMask) ComputeCutMasks(int averageChunkBytes)
    {
        var bits = Math.Clamp((int)Math.Round(Math.Log2(averageChunkBytes)), 6, 24);
        var normalMask = ((1UL << bits) - 1UL) << (64 - bits);
        var relaxedBits = Math.Max(4, bits - 2);
        var relaxedMask = ((1UL << relaxedBits) - 1UL) << (64 - relaxedBits);
        return (normalMask, relaxedMask);
    }

    private static int FindNextBoundary(
        ReadOnlySpan<byte> data, int offset, int minBytes, int avgBytes, int maxBytes, ulong normalMask, ulong relaxedMask)
    {
        var remaining = data.Length - offset;
        if (remaining <= minBytes) { return remaining; }

        var maxEnd = offset + Math.Min(maxBytes, remaining);
        var avgEnd = offset + Math.Min(avgBytes, remaining);
        var cursor = offset + minBytes;
        var hash = WarmRollingHash(data, offset, cursor);
        cursor = ScanUntilMaskMatch(data, cursor, avgEnd, normalMask, ref hash, out var hitNormal);
        if (!hitNormal && cursor < maxEnd)
        {
            cursor = ScanUntilMaskMatch(data, cursor, maxEnd, relaxedMask, ref hash, out _);
        }

        return cursor - offset;
    }

    private static ulong WarmRollingHash(ReadOnlySpan<byte> data, int offset, int cursor)
    {
        ulong hash = 0;
        for (var i = Math.Max(offset, cursor - 32); i < cursor; i++)
        {
            hash = (hash << 1) + RollingGearTable[data[i]];
        }

        return hash;
    }

    private static int ScanUntilMaskMatch(ReadOnlySpan<byte> data, int cursor, int limit, ulong mask, ref ulong hash, out bool matched)
    {
        while (cursor < limit)
        {
            hash = (hash << 1) + RollingGearTable[data[cursor++]];
            if ((hash & mask) == 0)
            {
                matched = true;
                return cursor;
            }
        }

        matched = false;
        return cursor;
    }

    private static ulong[] CreateDeterministicGearTable()
    {
        var table = new ulong[256];
        Span<byte> seed = stackalloc byte[8];
        Span<byte> digest = stackalloc byte[32];
        for (var i = 0; i < 256; i++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(seed, 0x44425F43_41535F00L + i);
            _ = SHA256.HashData(seed, digest);
            table[i] = BinaryPrimitives.ReadUInt64LittleEndian(digest[..8]);
        }

        return table;
    }
}

public sealed class InMemoryContentAddressedStore : IContentAddressedStore
{
    private readonly ConcurrentDictionary<ContentAddress, ContentAddress[]> _documentChunkManifests = new();
    private readonly ConcurrentDictionary<ContentAddress, byte[]> _deduplicatedChunks = new();

    public int UniqueStoredChunkCount => _deduplicatedChunks.Count;

    public async ValueTask<ContentAddress> StoreStreamAsync(Stream content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        return await StoreBytesAsync(buffer.ToArray(), ct);
    }

    public ValueTask<ContentAddress> StoreBytesAsync(ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var span = content.Span;
        var rootAddress = ContentAddress.FromBytes(span);
        if (_documentChunkManifests.ContainsKey(rootAddress)) { return ValueTask.FromResult(rootAddress); }

        var boundaries = ContentDefinedChunker.PartitionIntoChunks(span);
        var chunkAddresses = new ContentAddress[boundaries.Count];
        for (var i = 0; i < boundaries.Count; i++)
        {
            var chunkSpan = span.Slice(boundaries[i].ByteOffset, boundaries[i].ByteLength);
            var chunkAddress = ContentAddress.FromBytes(chunkSpan);
            _ = _deduplicatedChunks.GetOrAdd(chunkAddress, static (_, bytes) => bytes, chunkSpan.ToArray());
            chunkAddresses[i] = chunkAddress;
        }

        _documentChunkManifests[rootAddress] = chunkAddresses;
        return ValueTask.FromResult(rootAddress);
    }

    public ValueTask<Stream> OpenReadSliceAsync(ContentSlice slice, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_documentChunkManifests.TryGetValue(slice.Address, out var chunkAddresses))
        {
            throw new KeyNotFoundException($"ContentAddress '{slice.Address}' was not found in the content-addressed store.");
        }

        var assembled = ReadSliceFromChunks(chunkAddresses, slice.Address.ByteLength, slice.ByteOffset, slice.ByteLength);
        return ValueTask.FromResult<Stream>(new MemoryStream(assembled, writable: false));
    }

    public ValueTask<bool> ContainsAsync(ContentAddress address, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_documentChunkManifests.ContainsKey(address));
    }

    private byte[] ReadSliceFromChunks(ContentAddress[] chunkAddresses, long totalBytes, long byteOffset, long byteLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(byteOffset);
        ArgumentOutOfRangeException.ThrowIfNegative(byteLength);
        var clampedLength = Math.Clamp(byteLength, 0, Math.Max(0, totalBytes - byteOffset));
        var output = new byte[clampedLength];
        long chunkCursor = 0;
        var written = 0;
        foreach (var chunkAddress in chunkAddresses)
        {
            var chunk = _deduplicatedChunks[chunkAddress];
            var chunkEnd = chunkCursor + chunk.Length;
            if (chunkEnd > byteOffset && written < output.Length)
            {
                var startInChunk = (int)Math.Max(0, byteOffset - chunkCursor);
                var copyCount = (int)Math.Min(chunk.Length - startInChunk, output.Length - written);
                Buffer.BlockCopy(chunk, startInChunk, output, written, copyCount);
                written += copyCount;
            }

            chunkCursor = chunkEnd;
        }

        return output;
    }
}
