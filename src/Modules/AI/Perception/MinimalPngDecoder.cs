using System.IO.Compression;

namespace IntoChat.OS.Modules.AI.Perception;

internal static class MinimalPngDecoder
{
    private const int PngCapBytes = 196 * 1024;

    internal sealed record PngBorderSample(
        double BorderUniformity,
        double MeanBrightness,
        double MeanAlpha,
        double MeanR,
        double MeanG,
        double MeanB,
        double CenterBrightness,
        float[] Grid);

    public static bool TryParsePngChunks(byte[] bytes, out int width, out int height, out int bpp, out MemoryStream idat)
    {
        width = 0;
        height = 0;
        bpp = 0;
        idat = new MemoryStream();
        if (bytes.Length < 33 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
        {
            idat.Dispose();
            return false;
        }

        byte bitDepth = 8;
        byte colorType = 6;
        ParseChunks(bytes, ref width, ref height, ref bitDepth, ref colorType, idat);
        bpp = (bitDepth == 8 ? 1 : 0) * (colorType switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 });
        if (width > 0 && height > 0 && width <= 16384 && height <= 16384)
        {
            return true;
        }

        idat.Dispose();
        return false;
    }

    public static PngBorderSample? TrySamplePngPixels(int width, int height, int bpp, MemoryStream idat)
    {
        if (bpp == 0 || idat.Length == 0 || (long)width * height > 262_144)
        {
            return null;
        }

        try
        {
            var expected = (1 + (width * bpp)) * height;
            idat.Position = 0;
            using var zlib = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: true);
            var raw = new byte[expected];
            if (zlib.ReadAtLeast(raw, expected, throwOnEndOfStream: false) != expected)
            {
                return null;
            }

            return SampleRgbaBordersAndGrid(DecodeScanlines(raw, width, height, bpp), width, height, bpp);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static void ParseChunks(byte[] bytes, ref int width, ref int height, ref byte bitDepth, ref byte colorType, MemoryStream idat)
    {
        var pos = 8;
        while (pos + 12 <= bytes.Length)
        {
            var chunkLen = (bytes[pos] << 24) | (bytes[pos + 1] << 16) | (bytes[pos + 2] << 8) | bytes[pos + 3];
            if (chunkLen < 0 || pos + 12 + chunkLen > bytes.Length)
            {
                break;
            }

            var tag = bytes.AsSpan(pos + 4, 4);
            var dataPos = pos + 8;
            if (tag.SequenceEqual("IHDR"u8) && chunkLen >= 13)
            {
                width = (bytes[dataPos] << 24) | (bytes[dataPos + 1] << 16) | (bytes[dataPos + 2] << 8) | bytes[dataPos + 3];
                height = (bytes[dataPos + 4] << 24) | (bytes[dataPos + 5] << 16) | (bytes[dataPos + 6] << 8) | bytes[dataPos + 7];
                bitDepth = bytes[dataPos + 8];
                colorType = bytes[dataPos + 9];
            }
            else if (tag.SequenceEqual("IDAT"u8) && idat.Length < PngCapBytes)
            {
                idat.Write(bytes, dataPos, Math.Min(chunkLen, PngCapBytes - (int)idat.Length));
            }
            else if (tag.SequenceEqual("IEND"u8))
            {
                break;
            }

            pos += 12 + chunkLen;
        }
    }

    private static byte[] DecodeScanlines(byte[] raw, int width, int height, int bpp)
    {
        var stride = width * bpp;
        var rowLen = 1 + stride;
        var pixels = new byte[height * stride];
        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * rowLen];
            var srcOff = (y * rowLen) + 1;
            var dstOff = y * stride;
            for (var x = 0; x < stride; x++)
            {
                var left = x >= bpp ? pixels[dstOff + x - bpp] : 0;
                var up = y > 0 ? pixels[dstOff - stride + x] : 0;
                var upLeft = x >= bpp && y > 0 ? pixels[dstOff - stride + x - bpp] : 0;
                var pred = filter switch { 1 => left, 2 => up, 3 => (left + up) >> 1, 4 => Paeth(left, up, upLeft), _ => 0 };
                pixels[dstOff + x] = (byte)((raw[srcOff + x] + pred) & 0xFF);
            }
        }

        return pixels;
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : (pb <= pc ? b : c);
    }

    private static PngBorderSample SampleRgbaBordersAndGrid(byte[] pixels, int width, int height, int bpp)
    {
        var borderLums = new List<double>();
        var borderAlphas = new List<double>();
        double sumR = 0, sumG = 0, sumB = 0;
        var bxStep = Math.Max(1, width / 16);
        var byStep = Math.Max(1, height / 16);
        CollectBorders(pixels, width, height, bpp, bxStep, byStep, borderLums, borderAlphas, ref sumR, ref sumG, ref sumB);
        var grid = Build4x4Grid(pixels, width, height, bpp, bxStep, byStep);
        var count = Math.Max(1, borderLums.Count);
        var meanLum = borderLums.Count > 0 ? borderLums.Average() : 0.0;
        var meanAlpha = borderAlphas.Count > 0 ? borderAlphas.Average() : 1.0;
        var uniformHits = borderLums.Where((t, i) => Math.Abs(t - meanLum) <= 0.10 && Math.Abs(borderAlphas[i] - meanAlpha) <= 0.10).Count();
        var center = (grid[5] + grid[6] + grid[9] + grid[10]) * 0.25;
        return new PngBorderSample((double)uniformHits / count, meanLum, meanAlpha, sumR / count, sumG / count, sumB / count, center, grid);
    }

    private static void CollectBorders(
        byte[] pixels, int width, int height, int bpp, int bxStep, int byStep,
        List<double> borderLums, List<double> borderAlphas, ref double sumR, ref double sumG, ref double sumB)
    {
        for (var x = 0; x < width; x += bxStep)
        {
            AccumulateBorder(pixels, width, bpp, x, 0, borderLums, borderAlphas, ref sumR, ref sumG, ref sumB);
            if (height > 1)
            {
                AccumulateBorder(pixels, width, bpp, x, height - 1, borderLums, borderAlphas, ref sumR, ref sumG, ref sumB);
            }
        }

        for (var y = 0; y < height; y += byStep)
        {
            AccumulateBorder(pixels, width, bpp, 0, y, borderLums, borderAlphas, ref sumR, ref sumG, ref sumB);
            if (width > 1)
            {
                AccumulateBorder(pixels, width, bpp, width - 1, y, borderLums, borderAlphas, ref sumR, ref sumG, ref sumB);
            }
        }
    }

    private static float[] Build4x4Grid(byte[] pixels, int width, int height, int bpp, int bxStep, int byStep)
    {
        var grid = new float[16];
        var counts = new int[16];
        for (var y = 0; y < height; y += byStep)
        {
            var gy = Math.Min(3, y * 4 / height);
            for (var x = 0; x < width; x += bxStep)
            {
                var gx = Math.Min(3, x * 4 / width);
                var lum = ReadPixel(pixels, width, bpp, x, y, out var alpha, out _, out _, out _);
                var cell = (gy * 4) + gx;
                grid[cell] += (float)(lum * alpha);
                counts[cell]++;
            }
        }

        for (var i = 0; i < 16; i++)
        {
            if (counts[i] > 0)
            {
                grid[i] /= counts[i];
            }
        }

        return grid;
    }

    private static void AccumulateBorder(
        byte[] pixels, int width, int bpp, int x, int y,
        List<double> lums, List<double> alphas, ref double sumR, ref double sumG, ref double sumB)
    {
        var lum = ReadPixel(pixels, width, bpp, x, y, out var alpha, out var r, out var g, out var b);
        lums.Add(lum);
        alphas.Add(alpha);
        sumR += r;
        sumG += g;
        sumB += b;
    }

    private static double ReadPixel(byte[] pixels, int width, int bpp, int x, int y, out double alpha, out double r, out double g, out double b)
    {
        var off = ((y * width) + x) * bpp;
        alpha = bpp is 2 or 4 ? pixels[off + bpp - 1] / 255.0 : 1.0;
        if (bpp <= 2)
        {
            var gray = pixels[off] / 255.0;
            (r, g, b) = (gray, gray, gray);
            return gray;
        }

        r = pixels[off] / 255.0;
        g = pixels[off + 1] / 255.0;
        b = pixels[off + 2] / 255.0;
        return (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
    }
}
