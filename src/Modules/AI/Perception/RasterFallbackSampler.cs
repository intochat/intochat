using System.IO.Hashing;
using System.Text;

namespace IntoChat.OS.Modules.AI.Perception;

internal static class RasterFallbackSampler
{
    public static (int Width, int Height, double Uniformity, double Brightness) SampleFallbackGrid(byte[]? bytes, string pathOrUri, float[] grid)
    {
        if (bytes is { Length: >= 26 } && bytes[0] == 'B' && bytes[1] == 'M')
        {
            FillGridFromRawBytes(bytes.AsSpan(Math.Min(bytes.Length, 54)), grid, out var u, out var b);
            return (Math.Abs(BitConverter.ToInt32(bytes, 18)), Math.Abs(BitConverter.ToInt32(bytes, 22)), u, b);
        }

        if (bytes is { Length: > 0 })
        {
            FillGridFromRawBytes(bytes, grid, out var u, out var b);
            return (64, 64, u, b);
        }

        FillGridFromSyntheticSeed(Encoding.UTF8.GetBytes(string.IsNullOrEmpty(pathOrUri) ? "image" : pathOrUri), pathOrUri, grid, out var su, out var sb);
        return (64, 64, su, sb);
    }

    public static void FillGridFromRawBytes(ReadOnlySpan<byte> raw, float[] grid, out double uniformity, out double brightness)
    {
        var stride = Math.Max(1, raw.Length / 16);
        for (var i = 0; i < 16; i++)
        {
            grid[i] = raw[Math.Min(raw.Length - 1, i * stride)] / 255f;
        }

        ComputeGridBorderStats(grid, out uniformity, out brightness);
    }

    public static void ComputeGridBorderStats(float[] grid, out double uniformity, out double brightness)
    {
        var border = new float[12];
        var idx = 0;
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                if (x == 0 || y == 0 || x == 3 || y == 3)
                {
                    border[idx++] = grid[(y * 4) + x];
                }
            }
        }

        brightness = border.Average();
        var mean = brightness;
        uniformity = (double)border.Count(v => Math.Abs(v - mean) <= 0.12) / border.Length;
    }

    private static void FillGridFromSyntheticSeed(byte[] seedBytes, string pathOrUri, float[] grid, out double uniformity, out double brightness)
    {
        var isWhiteHint = pathOrUri.Contains("white", StringComparison.OrdinalIgnoreCase)
            || pathOrUri.Contains("studio", StringComparison.OrdinalIgnoreCase)
            || pathOrUri.Contains("product", StringComparison.OrdinalIgnoreCase)
            || pathOrUri.Contains("transparent", StringComparison.OrdinalIgnoreCase);
        var h = XxHash64.HashToUInt64(seedBytes);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var isBorder = x == 0 || y == 0 || x == 3 || y == 3;
                var mixed = h ^ (ulong)((y * 4) + x + 1);
                mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9UL;
                mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EBUL;
                grid[(y * 4) + x] = isWhiteHint ? (isBorder ? 0.98f : 0.35f) : (((mixed ^ (mixed >> 31)) & 0xFFUL) / 255f);
            }
        }

        ComputeGridBorderStats(grid, out uniformity, out brightness);
    }
}
