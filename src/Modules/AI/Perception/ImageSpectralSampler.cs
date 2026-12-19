using System.Diagnostics;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Perception;

internal static class ImageSpectralSampler
{
    private const int FileCapBytes = 512 * 1024;

    public static RasterPerceptionMetrics Inspect(string? rawInput, string? resolvedSource)
    {
        var sw = Stopwatch.StartNew();
        var bytes = ReadSourceBytes(resolvedSource);
        if (bytes is { Length: > 0 } && TryInspectPngHeader(bytes, out var pngMetrics, sw))
        {
            return pngMetrics;
        }

        var grid = new float[64];
        var (width, height, uniformity, brightness) = RasterFallbackSampler.SampleFallbackGrid(bytes, rawInput ?? string.Empty, grid);
        var spec = SpectralLaplacianBasis.Decompose2DSignalGrid(grid, 8, 8, sigma: 0.25f, targetEmbeddingDim: EntityPerceptionService.ImageSpectralDimensions);
        var fastBackdrop = uniformity >= 0.85 && brightness >= 0.82 && spec.HighFrequencyBoundaryEnergy < 18f;
        sw.Stop();
        return new RasterPerceptionMetrics(width, height, brightness, uniformity, spec.HighFrequencyBoundaryEnergy, fastBackdrop, spec.CanonicalSpectralEmbedding, sw.Elapsed.TotalMilliseconds);
    }

    private static byte[]? ReadSourceBytes(string? resolvedSource)
    {
        if (string.IsNullOrWhiteSpace(resolvedSource))
        {
            return null;
        }

        if (resolvedSource.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var commaIdx = resolvedSource.IndexOf(',');
            return commaIdx > 0 && commaIdx + 1 < resolvedSource.Length ? TryDecodeBase64(resolvedSource[(commaIdx + 1)..]) : null;
        }

        return File.Exists(resolvedSource) ? TryReadFilePrefix(resolvedSource) : null;
    }

    private static byte[]? TryDecodeBase64(string base64)
    {
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static byte[]? TryReadFilePrefix(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var cap = (int)Math.Min(fs.Length, FileCapBytes);
            var buffer = new byte[cap];
            var read = fs.ReadAtLeast(buffer, cap, throwOnEndOfStream: false);
            return read == cap ? buffer : buffer[..read];
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static bool TryInspectPngHeader(byte[] bytes, out RasterPerceptionMetrics metrics, Stopwatch sw)
    {
        metrics = default;
        if (!MinimalPngDecoder.TryParsePngChunks(bytes, out var width, out var height, out var bpp, out var idat))
        {
            return false;
        }

        using (idat)
        {
            var grid = new float[16];
            var sample = MinimalPngDecoder.TrySamplePngPixels(width, height, bpp, idat);
            if (sample is null)
            {
                RasterFallbackSampler.FillGridFromRawBytes(bytes, grid, out var fbUniformity, out var fbBrightness);
                sample = new MinimalPngDecoder.PngBorderSample(fbUniformity, fbBrightness, 1.0, fbBrightness, fbBrightness, fbBrightness, fbBrightness, grid);
            }

            metrics = BuildPngMetrics(width, height, sample, sw);
            return true;
        }
    }

    private static RasterPerceptionMetrics BuildPngMetrics(int width, int height, MinimalPngDecoder.PngBorderSample s, Stopwatch sw)
    {
        var spec = SpectralLaplacianBasis.Decompose2DSignalGrid(s.Grid, 4, 4, sigma: 0.25f, targetEmbeddingDim: 48);
        var embedding = new float[EntityPerceptionService.ImageSpectralDimensions];
        spec.CanonicalSpectralEmbedding.AsSpan(0, 48).CopyTo(embedding.AsSpan(0, 48));
        var tail = embedding.AsSpan(48, 16);
        tail[0] = (float)s.MeanR * 2.0f;
        tail[1] = (float)s.MeanG * 2.0f;
        tail[2] = (float)s.MeanB * 2.0f;
        tail[3] = (float)s.MeanBrightness * 2.0f;
        tail[4] = (float)s.MeanAlpha;
        tail[5] = (float)Math.Max(0.0, s.MeanG - Math.Max(s.MeanR, s.MeanB)) * 3.0f;
        tail[6] = (float)Math.Min(s.MeanR, Math.Min(s.MeanG, s.MeanB)) * 2.5f;
        tail[7] = (float)(1.0 - s.MeanBrightness) * 2.0f;
        tail[8] = (float)Math.Max(0.0, s.MeanB - Math.Max(s.MeanR, s.MeanG)) * 3.0f;
        tail[9] = (float)Math.Max(0.0, s.MeanR - Math.Max(s.MeanG, s.MeanB)) * 2.5f;
        tail[10] = (float)s.BorderUniformity * 1.5f;
        tail[11] = (float)s.CenterBrightness;
        tail[12] = (float)Math.Abs(s.MeanBrightness - s.CenterBrightness) * 1.5f;
        tail[13] = Math.Min(2.0f, spec.HighFrequencyBoundaryEnergy / 12.0f);
        tail[14] = width > 0 && height > 0 ? MathF.Min(2.0f, (float)width / height) : 1.0f;
        tail[15] = 0.5f;
        EntityPerceptionService.NormalizeUnitL2(embedding);

        var fastBackdrop = s.BorderUniformity >= 0.85 && (s.MeanAlpha <= 0.15 || s.MeanBrightness >= 0.85) && spec.HighFrequencyBoundaryEnergy < 12f;
        sw.Stop();
        return new RasterPerceptionMetrics(width, height, s.MeanBrightness, s.BorderUniformity, spec.HighFrequencyBoundaryEnergy, fastBackdrop, embedding, sw.Elapsed.TotalMilliseconds);
    }
}
