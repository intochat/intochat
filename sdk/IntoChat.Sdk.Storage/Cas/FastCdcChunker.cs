using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;

namespace IntoChat.Sdk.Storage.Cas;

public readonly record struct FastCdcChunkSlice(int Offset, int Length, ShardCid Cid);

public static class FastCdcChunker
{
    public const int MinChunkBytes = 2048;
    public const int AvgChunkBytes = 8192;
    public const int MaxChunkBytes = 32768;

    private const ulong MaskS = 0x0003_5903_0353_0000UL;
    private const ulong MaskL = 0x0000_D901_0353_0000UL;

    private static readonly ulong[] GearTable = BuildGearTable();

    public static IReadOnlyList<FastCdcChunkSlice> Chunk(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return [];
        }

        var slices = new List<FastCdcChunkSlice>((data.Length / AvgChunkBytes) + 1);
        var offset = 0;
        while (offset < data.Length)
        {
            var length = FindCutPoint(data[offset..]);
            var cid = ShardCid.Compute(data.Slice(offset, length));
            slices.Add(new FastCdcChunkSlice(offset, length, cid));
            offset += length;
        }

        return slices;
    }

    public static IReadOnlyList<FastCdcChunkSlice> Chunk(ReadOnlyMemory<byte> data) => Chunk(data.Span);

    private static int FindCutPoint(ReadOnlySpan<byte> remaining)
    {
        if (remaining.Length <= MinChunkBytes)
        {
            return remaining.Length;
        }

        var maxEnd = Math.Min(remaining.Length, MaxChunkBytes);
        var normalEnd = Math.Min(remaining.Length, AvgChunkBytes);
        ulong fingerprint = 0;
        var index = MinChunkBytes;

        while (index < normalEnd)
        {
            fingerprint = (fingerprint << 1) + GearTable[remaining[index++]];
            if ((fingerprint & MaskS) == 0)
            {
                return index;
            }
        }

        while (index < maxEnd)
        {
            fingerprint = (fingerprint << 1) + GearTable[remaining[index++]];
            if ((fingerprint & MaskL) == 0)
            {
                return index;
            }
        }

        return maxEnd;
    }

    private static ulong[] BuildGearTable()
    {
        var table = new ulong[256];
        ulong state = 0x9E37_79B9_7F4A_7C15UL;
        for (var i = 0; i < table.Length; i++)
        {
            state += 0x9E37_79B9_7F4A_7C15UL;
            var z = state;
            z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EBUL;
            table[i] = z ^ (z >> 31);
        }

        return table;
    }
}
