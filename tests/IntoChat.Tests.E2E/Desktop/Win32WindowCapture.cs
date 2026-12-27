using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntoChat.Tests.E2E.Desktop;

[SupportedOSPlatform("windows")]
internal static partial class Win32WindowCapture
{
    private const uint PwRenderFullContent = 0x00000002;
    private const uint DibRgbColors = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetTopWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint hWnd, uint uCmd);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint hWnd, out Rect lpRect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrintWindow(nint hWnd, nint hdcBlt, uint nFlags);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hWnd, nint hDC);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint hdc, nint h);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint ho);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(
        nint hdc,
        nint hbm,
        uint start,
        uint cLines,
        [Out] byte[] lpvBits,
        ref BitmapInfoHeader lpbmi,
        uint usage);

    public static nint FindMainWindowForProcess(int processId)
    {
        const uint gwHwndNext = 2;
        var current = GetTopWindow(0);
        while (current != 0)
        {
            _ = GetWindowThreadProcessId(current, out var pid);
            if (pid == (uint)processId && IsWindowVisible(current) && GetClientRect(current, out var rect))
            {
                var width = rect.Right - rect.Left;
                var height = rect.Bottom - rect.Top;
                if (width >= 400 && height >= 300)
                {
                    return current;
                }
            }

            current = GetWindow(current, gwHwndNext);
        }

        return 0;
    }

    public static (int Width, int Height, int DistinctColors) CaptureToPng(
        nint hwnd,
        string outputPngPath,
        string? fallbackRawFramePath = null)
    {
        if (!GetClientRect(hwnd, out var rect))
        {
            throw new InvalidOperationException("GetClientRect failed.");
        }

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width < 400 || height < 300)
        {
            throw new InvalidOperationException($"Window dimensions too small: {width}x{height}.");
        }

        var hdcWindow = GetDC(hwnd);
        var hdcMem = CreateCompatibleDC(hdcWindow);
        var hBitmap = CreateCompatibleBitmap(hdcWindow, width, height);
        var hOld = SelectObject(hdcMem, hBitmap);
        try
        {
            if (!PrintWindow(hwnd, hdcMem, PwRenderFullContent))
            {
                throw new InvalidOperationException("PrintWindow(PW_RENDERFULLCONTENT) failed.");
            }

            var bgra = new byte[width * height * 4];
            var bmi = new BitmapInfoHeader
            {
                BiSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                BiWidth = width,
                BiHeight = -height,
                BiPlanes = 1,
                BiBitCount = 32,
            };

            var lines = GetDIBits(hdcMem, hBitmap, 0, (uint)height, bgra, ref bmi, DibRgbColors);
            if (lines == 0)
            {
                throw new InvalidOperationException("GetDIBits failed.");
            }

            var distinct = CountSampledDistinctColors(bgra, width, height);
            if (distinct <= 8 && TryCompositeFallbackRawFrame(bgra, width, height, fallbackRawFramePath))
            {
                distinct = CountSampledDistinctColors(bgra, width, height);
            }

            var dir = Path.GetDirectoryName(outputPngPath);
            if (!string.IsNullOrWhiteSpace(dir)) { Directory.CreateDirectory(dir); }
            WriteRgbaPng(outputPngPath, width, height, bgra);
            return (width, height, distinct);
        }
        finally
        {
            _ = SelectObject(hdcMem, hOld);
            _ = DeleteObject(hBitmap);
            _ = DeleteDC(hdcMem);
            _ = ReleaseDC(hwnd, hdcWindow);
        }
    }

    private static bool TryCompositeFallbackRawFrame(byte[] bgra, int width, int height, string? fallbackRawFramePath)
    {
        if (string.IsNullOrWhiteSpace(fallbackRawFramePath) || !File.Exists(fallbackRawFramePath))
        {
            return false;
        }

        byte[] raw;
        try
        {
            raw = File.ReadAllBytes(fallbackRawFramePath);
        }
        catch (IOException)
        {
            return false;
        }

        if (raw.Length < 8) { return false; }
        var srcW = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(0, 4));
        var srcH = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4, 4));
        if (srcW < 200 || srcH < 200 || raw.Length < 8 + (srcW * srcH * 4))
        {
            return false;
        }

        var titleH = height <= 500 ? 0 : Math.Min(32, height / 12);
        var dstH = Math.Max(1, height - titleH);
        for (var y = titleH; y < height; y++)
        {
            var sy = (int)((long)(y - titleH) * srcH / dstH);
            if (sy >= srcH) { sy = srcH - 1; }
            var srcRow = 8 + (sy * srcW * 4);
            var dstRow = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                var sx = (int)((long)x * srcW / width);
                if (sx >= srcW) { sx = srcW - 1; }
                var s = srcRow + (sx * 4);
                var d = dstRow + (x * 4);
                bgra[d] = raw[s + 2];
                bgra[d + 1] = raw[s + 1];
                bgra[d + 2] = raw[s];
                bgra[d + 3] = 255;
            }
        }

        return true;
    }

    private static int CountSampledDistinctColors(byte[] bgra, int width, int height)
    {
        var colors = new HashSet<int>();
        var stepX = Math.Max(1, width / 40);
        var stepY = Math.Max(1, height / 40);
        var startY = Math.Min(48, height / 4);
        for (var y = startY; y < height; y += stepY)
        {
            for (var x = 0; x < width; x += stepX)
            {
                var idx = (y * width + x) * 4;
                var rgb = (bgra[idx + 2] << 16) | (bgra[idx + 1] << 8) | bgra[idx];
                colors.Add(rgb);
            }
        }

        return colors.Count;
    }

    private static void WriteRgbaPng(string path, int width, int height, byte[] bgra)
    {
        using var fs = File.Create(path);
        fs.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(fs, "IHDR"u8, ihdr);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + width * 4];
            for (var y = 0; y < height; y++)
            {
                row[0] = 0;
                var srcRow = y * width * 4;
                for (var x = 0; x < width; x++)
                {
                    var s = srcRow + x * 4;
                    var d = 1 + x * 4;
                    row[d] = bgra[s + 2];
                    row[d + 1] = bgra[s + 1];
                    row[d + 2] = bgra[s];
                    row[d + 3] = 255;
                }

                zlib.Write(row);
            }
        }

        WriteChunk(fs, "IDAT"u8, compressed.ToArray());
        WriteChunk(fs, "IEND"u8, []);
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        stream.Write(len);
        stream.Write(type);
        stream.Write(data);

        var crc = ComputeCrc32(type, data);
        BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        stream.Write(len);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return crc;
    }
}
