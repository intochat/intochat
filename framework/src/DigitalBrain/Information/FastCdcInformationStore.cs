using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace DigitalBrain.Information;

public static class FastCdcChunker
{
    public const int DefaultMinSize = 8 * 1024;
    public const int DefaultAvgSize = 32 * 1024;
    public const int DefaultMaxSize = 128 * 1024;

    private static readonly ulong[] GearTable = CreateDeterministicGearTable();

    public static IReadOnlyList<(int Offset, int Length)> Chunk(
        ReadOnlySpan<byte> data,
        int minSize = DefaultMinSize,
        int avgSize = DefaultAvgSize,
        int maxSize = DefaultMaxSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(minSize, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(avgSize, minSize);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSize, avgSize);
        if (data.IsEmpty) { return [(0, 0)]; }

        var (normalMask, relaxedMask) = ComputeMasks(avgSize);
        var chunks = new List<(int Offset, int Length)>(Math.Max(1, (data.Length / avgSize) + 2));
        var offset = 0;
        while (offset < data.Length)
        {
            var len = NextChunkLength(data, offset, minSize, avgSize, maxSize, normalMask, relaxedMask);
            chunks.Add((offset, len));
            offset += len;
        }

        return chunks;
    }

    private static (ulong NormalMask, ulong RelaxedMask) ComputeMasks(int avgSize)
    {
        var bits = Math.Clamp((int)Math.Round(Math.Log2(avgSize)), 6, 24);
        var normalMask = ((1UL << bits) - 1UL) << (64 - bits);
        var relaxedBits = Math.Max(4, bits - 2);
        var relaxedMask = ((1UL << relaxedBits) - 1UL) << (64 - relaxedBits);
        return (normalMask, relaxedMask);
    }

    private static int NextChunkLength(
        ReadOnlySpan<byte> data, int offset, int minSize, int avgSize, int maxSize, ulong normalMask, ulong relaxedMask)
    {
        var remaining = data.Length - offset;
        if (remaining <= minSize) { return remaining; }

        var limit = offset + Math.Min(maxSize, remaining);
        var normalSwitch = offset + Math.Min(avgSize, remaining);
        var pos = offset + minSize;
        var fp = WarmFingerprint(data, offset, pos);
        pos = ScanToMask(data, pos, normalSwitch, normalMask, ref fp, out var hitNormal);
        if (!hitNormal && pos < limit)
        {
            pos = ScanToMask(data, pos, limit, relaxedMask, ref fp, out _);
        }

        return pos - offset;
    }

    private static ulong WarmFingerprint(ReadOnlySpan<byte> data, int offset, int pos)
    {
        ulong fp = 0;
        for (var w = Math.Max(offset, pos - 32); w < pos; w++)
        {
            fp = (fp << 1) + GearTable[data[w]];
        }

        return fp;
    }

    private static int ScanToMask(ReadOnlySpan<byte> data, int pos, int end, ulong mask, ref ulong fp, out bool matched)
    {
        while (pos < end)
        {
            fp = (fp << 1) + GearTable[data[pos++]];
            if ((fp & mask) == 0)
            {
                matched = true;
                return pos;
            }
        }

        matched = false;
        return pos;
    }

    private static ulong[] CreateDeterministicGearTable()
    {
        var table = new ulong[256];
        Span<byte> seed = stackalloc byte[8];
        Span<byte> digest = stackalloc byte[32];
        for (var i = 0; i < 256; i++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(seed, 0x4447495F_43444300L + i);
            _ = SHA256.HashData(seed, digest);
            table[i] = BinaryPrimitives.ReadUInt64LittleEndian(digest[..8]);
        }

        return table;
    }
}

public sealed class FastCdcInformationStore : IInformationStore
{
    private readonly ConcurrentDictionary<Cid, Cid[]> _manifests = new();
    private readonly ConcurrentDictionary<Cid, byte[]> _chunks = new();

    public int UniqueChunkCount => _chunks.Count;

    public async ValueTask<Cid> PutAsync(Stream content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        return await PutBytesAsync(buffer.ToArray(), ct);
    }

    public ValueTask<Cid> PutBytesAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var span = payload.Span;
        var rootCid = Cid.FromBytes(span);
        if (_manifests.ContainsKey(rootCid)) { return ValueTask.FromResult(rootCid); }

        var ranges = FastCdcChunker.Chunk(span);
        var chunkCids = new Cid[ranges.Count];
        for (var i = 0; i < ranges.Count; i++)
        {
            var slice = span.Slice(ranges[i].Offset, ranges[i].Length);
            var chunkCid = Cid.FromBytes(slice);
            _ = _chunks.GetOrAdd(chunkCid, static (_, bytes) => bytes, slice.ToArray());
            chunkCids[i] = chunkCid;
        }

        _manifests[rootCid] = chunkCids;
        return ValueTask.FromResult(rootCid);
    }

    public ValueTask<Stream> OpenReadAsync(Cid cid, long offset = 0, long? length = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_manifests.TryGetValue(cid, out var chunkCids))
        {
            throw new KeyNotFoundException($"Information CID '{cid}' is not present in this CAS store.");
        }

        var assembled = AssembleSlice(chunkCids, cid.SizeBytes, offset, length);
        return ValueTask.FromResult<Stream>(new MemoryStream(assembled, writable: false));
    }

    public ValueTask<bool> ExistsAsync(Cid cid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_manifests.ContainsKey(cid));
    }

    private byte[] AssembleSlice(Cid[] chunkCids, long totalSize, long offset, long? length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        var take = Math.Clamp(length ?? (totalSize - offset), 0, Math.Max(0, totalSize - offset));
        var output = new byte[take];
        long cursor = 0;
        var written = 0;
        foreach (var chunkCid in chunkCids)
        {
            var chunk = _chunks[chunkCid];
            var chunkEnd = cursor + chunk.Length;
            if (chunkEnd > offset && written < output.Length)
            {
                var startInChunk = (int)Math.Max(0, offset - cursor);
                var count = (int)Math.Min(chunk.Length - startInChunk, output.Length - written);
                Buffer.BlockCopy(chunk, startInChunk, output, written, count);
                written += count;
            }

            cursor = chunkEnd;
        }

        return output;
    }
}
