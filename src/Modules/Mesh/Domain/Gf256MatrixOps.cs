namespace IntoChat.Mesh.Domain;

internal static class Gf256MatrixOps
{
    public const int DataShards = 4;
    public const int ParityShards = 4;
    public const int TotalShards = DataShards + ParityShards;

    private static readonly byte[] ExpTable = BuildExpTable();
    private static readonly byte[] LogTable = BuildLogTable(ExpTable);
    public static readonly byte[,] EncodingMatrix = BuildSystematicCauchyMatrix();

    public static void MultiplyAccumulate(ReadOnlySpan<byte> src, byte coeff, Span<byte> dst)
    {
        if (coeff == 0)
        {
            return;
        }

        for (var i = 0; i < src.Length; i++)
        {
            dst[i] ^= GfMul(src[i], coeff);
        }
    }

    public static byte[,] InvertSubmatrix(IReadOnlyList<int> presentRows)
    {
        var aug = new byte[DataShards, DataShards * 2];
        for (var r = 0; r < DataShards; r++)
        {
            for (var c = 0; c < DataShards; c++)
            {
                aug[r, c] = EncodingMatrix[presentRows[r], c];
            }

            aug[r, DataShards + r] = 1;
        }

        for (var col = 0; col < DataShards; col++)
        {
            SwapAndScalePivot(aug, col);
            EliminateColumn(aug, col);
        }

        return ExtractInverse(aug);
    }

    private static void SwapAndScalePivot(byte[,] aug, int col)
    {
        var pivot = col;
        while (pivot < DataShards && aug[pivot, col] == 0)
        {
            pivot++;
        }

        if (pivot != col)
        {
            for (var c = 0; c < DataShards * 2; c++)
            {
                (aug[col, c], aug[pivot, c]) = (aug[pivot, c], aug[col, c]);
            }
        }

        var invPivot = GfInv(aug[col, col]);
        for (var c = 0; c < DataShards * 2; c++)
        {
            aug[col, c] = GfMul(aug[col, c], invPivot);
        }
    }

    private static void EliminateColumn(byte[,] aug, int col)
    {
        for (var r = 0; r < DataShards; r++)
        {
            if (r == col || aug[r, col] == 0)
            {
                continue;
            }

            var factor = aug[r, col];
            for (var c = 0; c < DataShards * 2; c++)
            {
                aug[r, c] ^= GfMul(factor, aug[col, c]);
            }
        }
    }

    private static byte[,] ExtractInverse(byte[,] aug)
    {
        var inv = new byte[DataShards, DataShards];
        for (var r = 0; r < DataShards; r++)
        {
            for (var c = 0; c < DataShards; c++)
            {
                inv[r, c] = aug[r, DataShards + c];
            }
        }

        return inv;
    }

    private static byte[] BuildExpTable()
    {
        var exp = new byte[512];
        var x = 1;
        for (var i = 0; i < 255; i++)
        {
            exp[i] = (byte)x;
            x <<= 1;
            if ((x & 0x100) != 0)
            {
                x ^= 0x11D;
            }
        }

        for (var i = 255; i < 512; i++)
        {
            exp[i] = exp[i - 255];
        }

        return exp;
    }

    private static byte[] BuildLogTable(byte[] exp)
    {
        var log = new byte[256];
        for (var i = 0; i < 255; i++)
        {
            log[exp[i]] = (byte)i;
        }

        return log;
    }

    private static byte[,] BuildSystematicCauchyMatrix()
    {
        var m = new byte[TotalShards, DataShards];
        for (var i = 0; i < DataShards; i++)
        {
            m[i, i] = 1;
        }

        for (var r = 0; r < ParityShards; r++)
        {
            for (var c = 0; c < DataShards; c++)
            {
                m[DataShards + r, c] = GfInv((byte)((DataShards + r) ^ c));
            }
        }

        return m;
    }

    internal static byte GfMul(byte a, byte b) => a == 0 || b == 0 ? (byte)0 : ExpTable[LogTable[a] + LogTable[b]];

    internal static byte GfInv(byte a) => ExpTable[255 - LogTable[a]];
}
