using System.IO.Hashing;
using System.Numerics.Tensors;
using System.Text;
using DigitalBrain.Graph;

namespace IntoChat.OS.Apps.Skills;

internal static class SkillVectorEncoders
{
    public const int CodeStackDimensions = 768;
    public const int Aligned384Dimensions = 384;
    public const int ImageSpectralDimensions = 64;
    public const string CodeStackRepresentation = "code-stack-768";
    public const string Aligned384Representation = "aligned-384";
    public const string ImageSpectralRepresentation = "image-spectral-64";

    private static readonly char[] TokenSeparators =
        [' ', '\t', '\r', '\n', ',', '.', ';', ':', '(', ')', '{', '}', '[', ']', '<', '>', '"', '\'', '/', '\\'];

    public static float[] BuildCodeStack768(string prompt)
    {
        var result = new float[CodeStackDimensions];
        var treeSpec = SpectralLaplacianBasis.DecomposeStructuralTree(prompt, maxNodes: 24, targetEmbeddingDim: 384);
        treeSpec.CanonicalSpectralEmbedding.AsSpan(0, 384).CopyTo(result.AsSpan(0, 384));

        var secondHalf = result.AsSpan(384, 384);
        foreach (var sdk in DetectSdks(prompt))
        {
            AccumulateHashed(secondHalf, "sdk:" + sdk, 2.5f);
        }

        var fanOut = EstimateFanOut(prompt);
        AccumulateHashed(secondHalf, fanOut <= 2 ? "scope:small" : "scope:multi", 1.5f);
        AddPromptTokens(secondHalf, prompt);
        NormalizeUnitL2(result);
        return result;
    }

    public static float[] BuildAligned384(string text)
    {
        var vector = new float[Aligned384Dimensions];
        var tokens = text.Split([' ', '\t', '\r', '\n', ',', '.', ';', ':', '!', '?', '"', '\'', '(', ')', '[', ']', '{', '}', '/', '\\'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static w => w.Length >= 2)
            .Select(static w => w.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal);

        foreach (var token in tokens)
        {
            AccumulateHashed(vector, "w:" + token, 2.0f);
            var stem = Stem(token);
            if (!string.Equals(stem, token, StringComparison.Ordinal))
            {
                AccumulateHashed(vector, "s:" + stem, 1.6f);
            }

            AddCharNgrams(vector, $"<{token}>");
        }

        NormalizeUnitL2(vector);
        return vector;
    }

    public static float[] BuildImageSpectral64(
        byte r, byte g, byte b, byte a,
        byte centerR, byte centerG, byte centerB,
        bool noisyBorder, int seed)
    {
        var grid = BuildSampleGrid(r, g, b, a, centerR, centerG, centerB, noisyBorder, seed, out var uniformity, out var meanLum);
        var spec = SpectralLaplacianBasis.Decompose2DSignalGrid(grid, 4, 4, sigma: 0.25f, targetEmbeddingDim: 48);
        var embedding = new float[ImageSpectralDimensions];
        spec.CanonicalSpectralEmbedding.AsSpan(0, 48).CopyTo(embedding.AsSpan(0, 48));
        var tail = embedding.AsSpan(48, 16);
        PopulateSpectralTail(tail, r / 255.0, g / 255.0, b / 255.0, a / 255.0, meanLum, uniformity, (grid[5] + grid[6] + grid[9] + grid[10]) * 0.25, spec.HighFrequencyBoundaryEnergy);
        NormalizeUnitL2(embedding);
        return embedding;
    }

    private static float[] BuildSampleGrid(
        byte r, byte g, byte b, byte a,
        byte centerR, byte centerG, byte centerB,
        bool noisyBorder, int seed,
        out double uniformity, out double meanLum)
    {
        var grid = new float[16];
        var borderSamples = new List<double>(16);
        for (var gy = 0; gy < 4; gy++)
        {
            for (var gx = 0; gx < 4; gx++)
            {
                var isCenter = gx is 1 or 2 && gy is 1 or 2;
                var lum = isCenter
                    ? Luminance(centerR, centerG, centerB)
                    : SampleBorderLuminance(r, g, b, a, noisyBorder, seed, gx, gy);
                grid[(gy * 4) + gx] = (float)lum;
                if (!isCenter)
                {
                    borderSamples.Add(lum);
                }
            }
        }

        var avgLum = borderSamples.Average();
        meanLum = avgLum;
        uniformity = (double)borderSamples.Count(l => Math.Abs(l - avgLum) <= 0.10) / Math.Max(1, borderSamples.Count);
        return grid;
    }

    private static double SampleBorderLuminance(byte r, byte g, byte b, byte a, bool noisyBorder, int seed, int gx, int gy)
    {
        var delta = noisyBorder ? (((gx * 37) + (gy * 53) + (seed * 19)) % 90) - 45 : (seed % 5) - 2;
        var sr = (byte)Math.Clamp(r + delta, 0, 255);
        var sg = (byte)Math.Clamp(g + delta, 0, 255);
        var sb = (byte)Math.Clamp(b + delta, 0, 255);
        return Luminance(sr, sg, sb) * (a / 255.0);
    }

    private static double Luminance(byte r, byte g, byte b) => ((0.299 * r) + (0.587 * g) + (0.114 * b)) / 255.0;

    private static void PopulateSpectralTail(
        Span<float> tail, double meanR, double meanG, double meanB, double meanAlpha,
        double meanLum, double uniformity, double centerLum, float highFreqEnergy)
    {
        tail[0] = (float)meanR * 2.0f;
        tail[1] = (float)meanG * 2.0f;
        tail[2] = (float)meanB * 2.0f;
        tail[3] = (float)meanLum * 2.0f;
        tail[4] = (float)meanAlpha;
        tail[5] = (float)Math.Max(0.0, meanG - Math.Max(meanR, meanB)) * 3.0f;
        tail[6] = (float)Math.Min(meanR, Math.Min(meanG, meanB)) * 2.5f;
        tail[7] = (float)(1.0 - meanLum) * 2.0f;
        tail[8] = (float)Math.Max(0.0, meanB - Math.Max(meanR, meanG)) * 3.0f;
        tail[9] = (float)Math.Max(0.0, meanR - Math.Max(meanG, meanB)) * 2.5f;
        tail[10] = (float)uniformity * 1.5f;
        tail[11] = (float)centerLum;
        tail[12] = (float)Math.Abs(meanLum - centerLum) * 1.5f;
        tail[13] = Math.Min(2.0f, highFreqEnergy / 12.0f);
        tail[14] = 1.0f;
        tail[15] = 0.5f;
    }

    private static void AddPromptTokens(Span<float> target, string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return;
        }

        var tokens = prompt.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var limit = Math.Min(tokens.Length, 48);
        for (var i = 0; i < limit; i++)
        {
            if (tokens[i].Length >= 2)
            {
                AccumulateHashed(target, "tok:" + tokens[i].ToLowerInvariant(), 1.0f);
            }
        }
    }

    private static IReadOnlyList<string> DetectSdks(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var sdks = new List<string>(4);
        if (text.Contains("PublishAot", StringComparison.OrdinalIgnoreCase)
            || text.Contains("IsAotCompatible", StringComparison.OrdinalIgnoreCase)
            || text.Contains("NativeAOT", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Native AOT", StringComparison.OrdinalIgnoreCase))
        {
            sdks.Add("PublishAot");
        }

        if (text.Contains("Orleans", StringComparison.OrdinalIgnoreCase))
        {
            sdks.Add("Microsoft.Orleans");
        }

        if (text.Contains("Aspire", StringComparison.OrdinalIgnoreCase))
        {
            sdks.Add("Aspire");
        }

        if (text.Contains("Flutter", StringComparison.OrdinalIgnoreCase)
            || text.Contains("pubspec.yaml", StringComparison.OrdinalIgnoreCase)
            || text.Contains(".dart", StringComparison.OrdinalIgnoreCase))
        {
            sdks.Add("Flutter");
        }

        sdks.Sort(StringComparer.Ordinal);
        return sdks;
    }

    private static int EstimateFanOut(string prompt)
    {
        if (prompt.Contains("single file", StringComparison.OrdinalIgnoreCase)
            || prompt.Contains("typo", StringComparison.OrdinalIgnoreCase)
            || prompt.Contains("one file", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (prompt.Contains("refactor", StringComparison.OrdinalIgnoreCase)
            || prompt.Contains("solution", StringComparison.OrdinalIgnoreCase)
            || prompt.Contains("migrate", StringComparison.OrdinalIgnoreCase)
            || prompt.Contains("across", StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        return prompt.Length > 180 || prompt.Contains('\n', StringComparison.Ordinal) ? 3 : 1;
    }

    private static void AddCharNgrams(float[] vector, string padded)
    {
        for (var n = 3; n <= 4 && padded.Length >= n; n++)
        {
            for (var i = 0; i <= padded.Length - n; i++)
            {
                AccumulateHashed(vector, padded.Substring(i, n), 0.75f);
            }
        }
    }

    private static string Stem(string word)
    {
        if (word.Length > 5 && word.EndsWith("ing", StringComparison.Ordinal)) { return word[..^3]; }
        if (word.Length > 5 && word.EndsWith("ies", StringComparison.Ordinal)) { return word[..^3] + "y"; }
        if (word.Length > 4 && word.EndsWith("ed", StringComparison.Ordinal)) { return word[..^2]; }
        if (word.Length > 4 && word.EndsWith("es", StringComparison.Ordinal)) { return word[..^2]; }
        if (word.Length > 3 && word.EndsWith("s", StringComparison.Ordinal)) { return word[..^1]; }
        return word;
    }

    private static void AccumulateHashed(Span<float> target, string feature, float weight)
    {
        var byteCount = Encoding.UTF8.GetMaxByteCount(Math.Min(feature.Length, 80));
        Span<byte> utf8 = stackalloc byte[Math.Min(256, byteCount)];
        var written = Encoding.UTF8.GetBytes(feature.AsSpan(0, Math.Min(feature.Length, 80)), utf8);
        var hash = XxHash64.HashToUInt64(utf8[..written]);
        var idx = (int)(hash % (ulong)target.Length);
        var sign = ((hash >> 32) & 1UL) == 0UL ? 1.0f : -1.0f;
        target[idx] += sign * weight;
    }

    private static void NormalizeUnitL2(Span<float> vector)
    {
        var norm = TensorPrimitives.Norm(vector);
        if (norm > 1e-6f)
        {
            TensorPrimitives.Divide(vector, norm, vector);
        }
    }
}
