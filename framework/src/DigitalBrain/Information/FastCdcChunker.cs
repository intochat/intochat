using System.Buffers.Binary;
using System.Security.Cryptography;

namespace DigitalBrain.Information;

public readonly record struct InformationChunk(Cid Cid, int Offset, int Length);

public static class FastCdcChunker
{
    public const int DefaultMinSize = 8 * 1024;
    public const int DefaultAvgSize = 32 * 1024;
    public const int DefaultMaxSize = 128 * 1024;

    private static readonly ulong[] GearTable = CreateDeterministicGearTable();

    public static IReadOnlyList<InformationChunk> Chunk(
        ReadOnlySpan<byte> data,
        int minSize = DefaultMinSize,
        int avgSize = DefaultAvgSize,
        int maxSize = DefaultMaxSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(minSize, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(avgSize, minSize);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSize, avgSize);
        if (data.IsEmpty) { return [new InformationChunk(Cid.Compute([]), 0, 0)]; }

        var (normalMask, relaxedMask) = ComputeMasks(avgSize);
        var chunks = new List<InformationChunk>(Math.Max(1, (data.Length / avgSize) + 2));
        var offset = 0;
        while (offset < data.Length)
        {
            var len = NextChunkLength(data, offset, minSize, avgSize, maxSize, normalMask, relaxedMask);
            chunks.Add(new InformationChunk(Cid.Compute(data.Slice(offset, len)), offset, len));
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
            BinaryPrimitives.WriteInt64LittleEndian(seed, 0x494E544F_43444300L + i);
            _ = SHA256.HashData(seed, digest);
            table[i] = BinaryPrimitives.ReadUInt64LittleEndian(digest[..8]);
        }

        return table;
    }
}
