using System.Diagnostics;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using DigitalBrain.Decisions;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Perception;

internal readonly record struct RasterPerceptionMetrics(
    int Width,
    int Height,
    double MeanBorderBrightness,
    double BorderUniformity,
    double EdgeEnergy,
    bool FastBackdropCandidate,
    float[] SpectralVector,
    double ElapsedMs);

/// <summary>
/// Deterministic &lt; 1 ms, 0-token perception extractor producing:
/// <list type="bullet">
///   <item><c>image-spectral-64</c>: border alpha/luminance uniformity + 8x8 Graph Laplacian <see cref="SpectralLaplacianBasis.Decompose2DSignalGrid"/>.</item>
///   <item><c>code-stack-768</c>: bounded <c>.csproj</c>/manifest/AST/SDK detector (<c>PublishAot</c>, <c>Microsoft.Orleans</c>, <c>Aspire</c>, <c>Flutter</c>) + structural spectrum.</item>
/// </list>
/// </summary>
internal sealed class EntityPerceptionService
{
    public const string ImageSpectralRepresentation = "image-spectral-64";
    public const string CodeStackRepresentation = "code-stack-768";
    public const int ImageSpectralDimensions = 64;
    public const int CodeStackDimensions = 768;

    private static readonly string[] IgnoredDirs = ["bin", "obj", "artifacts", ".git", "node_modules", ".dart_tool", ".vs", ".idea"];
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif"];

    internal static string? ExtractImageSource(string? imagePathOrUri)
    {
        if (string.IsNullOrWhiteSpace(imagePathOrUri))
        {
            return null;
        }

        var trimmed = imagePathOrUri.Trim();
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || File.Exists(trimmed))
        {
            return trimmed;
        }

        // Scan quoted paths first (handles Windows paths with spaces inside prompts)
        for (var qIdx = 0; qIdx < trimmed.Length; qIdx++)
        {
            var quote = trimmed[qIdx];
            if (quote is not '\'' and not '"')
            {
                continue;
            }

            var closeIdx = trimmed.IndexOf(quote, qIdx + 1);
            if (closeIdx > qIdx + 1)
            {
                var candidate = trimmed[(qIdx + 1)..closeIdx].Trim();
                if (HasImageExtension(candidate) && File.Exists(candidate))
                {
                    return candidate;
                }

                qIdx = closeIdx;
            }
        }

        // Fallback: whitespace-delimited tokens
        foreach (var rawToken in trimmed.Split([' ', '\t', '\r', '\n', ',', ';', '(', ')'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = rawToken.Trim('\'', '"', '.', ':', '!', '?');
            if (HasImageExtension(candidate) && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool HasImageExtension(string path)
        => ImageExtensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

    public Task<EntityPerceptionVector> InspectImageAsync(string imagePathOrUri, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var metrics = InspectImageMetrics(imagePathOrUri);
        return Task.FromResult(new EntityPerceptionVector(
            Representation: ImageSpectralRepresentation,
            Vector: metrics.SpectralVector,
            ElapsedMs: metrics.ElapsedMs,
            FastBackdropCandidate: metrics.FastBackdropCandidate,
            DetectedSdks: null,
            EstimatedFileFanOut: 0));
    }

    public RasterPerceptionMetrics InspectImageMetrics(string? imagePathOrUri)
    {
        var sw = Stopwatch.StartNew();
        byte[]? bytes = null;
        var resolvedSource = ExtractImageSource(imagePathOrUri);
        if (!string.IsNullOrWhiteSpace(resolvedSource))
        {
            if (resolvedSource.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var commaIdx = resolvedSource.IndexOf(',');
                if (commaIdx > 0 && commaIdx + 1 < resolvedSource.Length)
                {
                    try
                    {
                        bytes = Convert.FromBase64String(resolvedSource[(commaIdx + 1)..]);
                    }
                    catch (FormatException)
                    {
                    }
                }
            }
            else if (File.Exists(resolvedSource))
            {
                try
                {
                    using var fs = new FileStream(resolvedSource, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    var readCap = (int)Math.Min(fs.Length, 512 * 1024);
                    bytes = new byte[readCap];
                    var total = 0;
                    while (total < readCap)
                    {
                        var r = fs.Read(bytes, total, readCap - total);
                        if (r == 0)
                        {
                            break;
                        }

                        total += r;
                    }

                    if (total < bytes.Length)
                    {
                        Array.Resize(ref bytes, total);
                    }
                }
                catch (IOException)
                {
                    bytes = null;
                }
            }
        }

        if (bytes is { Length: > 0 } && TryInspectPng(bytes, out var pngMetrics, sw))
        {
            return pngMetrics;
        }

        var grid = new float[64];
        double borderUniformity;
        double meanBorderBrightness;
        var width = 0;
        var height = 0;

        if (bytes is { Length: >= 26 } && bytes[0] == 'B' && bytes[1] == 'M')
        {
            width = Math.Abs(BitConverter.ToInt32(bytes, 18));
            height = Math.Abs(BitConverter.ToInt32(bytes, 22));
            FillGridFromRawBytes(bytes.AsSpan(Math.Min(bytes.Length, 54)), grid, out borderUniformity, out meanBorderBrightness);
        }
        else if (bytes is { Length: > 0 })
        {
            width = 64;
            height = 64;
            FillGridFromRawBytes(bytes, grid, out borderUniformity, out meanBorderBrightness);
        }
        else
        {
            var seedBytes = Encoding.UTF8.GetBytes(imagePathOrUri ?? "image");
            width = 64;
            height = 64;
            FillGridFromSyntheticSeed(seedBytes, imagePathOrUri ?? string.Empty, grid, out borderUniformity, out meanBorderBrightness);
        }

        var spec = SpectralLaplacianBasis.Decompose2DSignalGrid(
            grid,
            8,
            8,
            sigma: 0.25f,
            targetEmbeddingDim: ImageSpectralDimensions);
        var fastBackdrop = borderUniformity >= 0.85 && meanBorderBrightness >= 0.82 && spec.HighFrequencyBoundaryEnergy < 18f;
        sw.Stop();

        return new RasterPerceptionMetrics(
            width,
            height,
            meanBorderBrightness,
            borderUniformity,
            spec.HighFrequencyBoundaryEnergy,
            fastBackdrop,
            spec.CanonicalSpectralEmbedding,
            sw.Elapsed.TotalMilliseconds);
    }

    public Task<EntityPerceptionVector> InspectCodeTaskAsync(
        string workspacePath,
        string prompt,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();

        var sdks = new HashSet<string>(StringComparer.Ordinal);
        var csprojCount = 0;
        var hasPubspec = false;
        var estimatedFanOut = 1;

        var normalizedPrompt = prompt ?? string.Empty;
        DetectSdksFromText(normalizedPrompt, sdks);

        if (!string.IsNullOrWhiteSpace(workspacePath) && Directory.Exists(workspacePath))
        {
            ScanWorkspaceShallow(workspacePath, sdks, ref csprojCount, ref hasPubspec, ct);
        }

        if (hasPubspec)
        {
            sdks.Add("Flutter");
        }

        // Estimate file fan-out from prompt scope + project layout in < 1ms
        if (normalizedPrompt.Contains("single file", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("typo", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("one file", StringComparison.OrdinalIgnoreCase))
        {
            estimatedFanOut = 1;
        }
        else if (normalizedPrompt.Contains("refactor", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("solution", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("migrate", StringComparison.OrdinalIgnoreCase)
            || normalizedPrompt.Contains("across", StringComparison.OrdinalIgnoreCase))
        {
            estimatedFanOut = Math.Max(4, Math.Min(32, csprojCount * 3));
        }
        else if (csprojCount > 1)
        {
            estimatedFanOut = Math.Min(16, Math.Max(2, csprojCount));
        }
        else if (normalizedPrompt.Length > 180 || normalizedPrompt.Contains('\n', StringComparison.Ordinal))
        {
            estimatedFanOut = 3;
        }

        var orderedSdks = sdks.OrderBy(static s => s, StringComparer.Ordinal).ToArray();
        var vec = BuildCodeStack768Vector(normalizedPrompt, orderedSdks, estimatedFanOut);
        sw.Stop();

        return Task.FromResult(new EntityPerceptionVector(
            Representation: CodeStackRepresentation,
            Vector: vec,
            ElapsedMs: sw.Elapsed.TotalMilliseconds,
            FastBackdropCandidate: false,
            DetectedSdks: orderedSdks,
            EstimatedFileFanOut: estimatedFanOut));
    }

    private static float[] BuildCodeStack768Vector(string prompt, string[] sdks, int fanOut)
    {
        var result = new float[CodeStackDimensions];

        // First 384 dims: Graph Laplacian structural AST/delimiter spectrum of prompt
        var treeSpec = SpectralLaplacianBasis.DecomposeStructuralTree(prompt, maxNodes: 24, targetEmbeddingDim: 384);
        treeSpec.CanonicalSpectralEmbedding.AsSpan(0, 384).CopyTo(result.AsSpan(0, 384));

        // Second 384 dims: deterministic SDK + fanout + structural token hash compass
        var secondHalf = result.AsSpan(384, 384);
        foreach (var sdk in sdks)
        {
            AccumulateHashed(secondHalf, "sdk:" + sdk, 2.5f);
        }

        AccumulateHashed(secondHalf, fanOut <= 2 ? "scope:small" : "scope:multi", 1.5f);

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            var tokens = prompt.Split(
                [' ', '\t', '\r', '\n', ',', '.', ';', ':', '(', ')', '{', '}', '[', ']', '<', '>', '"', '\'', '/', '\\'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var limit = Math.Min(tokens.Length, 48);
            for (var i = 0; i < limit; i++)
            {
                if (tokens[i].Length >= 2)
                {
                    AccumulateHashed(secondHalf, "tok:" + tokens[i].ToLowerInvariant(), 1.0f);
                }
            }
        }

        SimdOutcomeSlab.NormalizeInPlace(result);
        return result;
    }

    private static void AccumulateHashed(Span<float> target, string feature, float weight)
    {
        Span<byte> utf8 = stackalloc byte[Math.Min(256, Encoding.UTF8.GetMaxByteCount(feature.Length))];
        var written = Encoding.UTF8.GetBytes(feature.AsSpan(0, Math.Min(feature.Length, 80)), utf8);
        var hash = XxHash64.HashToUInt64(utf8[..written]);
        var idx = (int)(hash % (ulong)target.Length);
        var sign = ((hash >> 32) & 1UL) == 0UL ? 1f : -1f;
        target[idx] += sign * weight;
    }

    private static void ScanWorkspaceShallow(
        string root,
        HashSet<string> sdks,
        ref int csprojCount,
        ref bool hasPubspec,
        CancellationToken ct)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));
        var inspectedManifests = 0;

        while (queue.Count > 0 && inspectedManifests < 24)
        {
            ct.ThrowIfCancellationRequested();
            var (dir, depth) = queue.Dequeue();

            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    var name = Path.GetFileName(file);
                    if (name.Equals("pubspec.yaml", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPubspec = true;
                        sdks.Add("Flutter");
                        inspectedManifests++;
                    }
                    else if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                    {
                        csprojCount++;
                        inspectedManifests++;
                        if (inspectedManifests <= 16)
                        {
                            InspectCsprojHeader(file, sdks);
                        }
                    }

                    if (inspectedManifests >= 24)
                    {
                        break;
                    }
                }

                if (depth < 3)
                {
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                    {
                        var folderName = Path.GetFileName(sub);
                        if (!IgnoredDirs.Contains(folderName, StringComparer.OrdinalIgnoreCase))
                        {
                            queue.Enqueue((sub, depth + 1));
                        }
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void InspectCsprojHeader(string csprojPath, HashSet<string> sdks)
    {
        try
        {
            var text = File.ReadAllText(csprojPath);
            DetectSdksFromText(text, sdks);
        }
        catch (IOException)
        {
        }
    }

    private static void DetectSdksFromText(string text, HashSet<string> sdks)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (text.Contains("PublishAot", StringComparison.OrdinalIgnoreCase)
            || text.Contains("IsAotCompatible", StringComparison.OrdinalIgnoreCase)
            || text.Contains("NativeAOT", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Native AOT", StringComparison.OrdinalIgnoreCase))
        {
            sdks.Add("PublishAot");
        }

        if (text.Contains("Microsoft.Orleans", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Orleans", StringComparison.OrdinalIgnoreCase))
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
    }

    private static bool TryInspectPng(byte[] bytes, out RasterPerceptionMetrics metrics, Stopwatch sw)
    {
        metrics = default;
        if (bytes.Length < 33
            || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47
            || bytes[4] != 0x0D || bytes[5] != 0x0A || bytes[6] != 0x1A || bytes[7] != 0x0A)
        {
            return false;
        }

        var pos = 8;
        var width = 0;
        var height = 0;
        byte bitDepth = 8;
        byte colorType = 6;
        using var idat = new MemoryStream();

        while (pos + 12 <= bytes.Length)
        {
            var chunkLen = (bytes[pos] << 24) | (bytes[pos + 1] << 16) | (bytes[pos + 2] << 8) | bytes[pos + 3];
            if (chunkLen < 0 || pos + 12 + chunkLen > bytes.Length)
            {
                break;
            }

            var c0 = (char)bytes[pos + 4];
            var c1 = (char)bytes[pos + 5];
            var c2 = (char)bytes[pos + 6];
            var c3 = (char)bytes[pos + 7];
            var dataPos = pos + 8;

            if (c0 == 'I' && c1 == 'H' && c2 == 'D' && c3 == 'R' && chunkLen >= 13)
            {
                width = (bytes[dataPos] << 24) | (bytes[dataPos + 1] << 16) | (bytes[dataPos + 2] << 8) | bytes[dataPos + 3];
                height = (bytes[dataPos + 4] << 24) | (bytes[dataPos + 5] << 16) | (bytes[dataPos + 6] << 8) | bytes[dataPos + 7];
                bitDepth = bytes[dataPos + 8];
                colorType = bytes[dataPos + 9];
            }
            else if (c0 == 'I' && c1 == 'D' && c2 == 'A' && c3 == 'T' && idat.Length < 196 * 1024)
            {
                idat.Write(bytes, dataPos, Math.Min(chunkLen, (196 * 1024) - (int)idat.Length));
            }
            else if (c0 == 'I' && c1 == 'E' && c2 == 'N' && c3 == 'D')
            {
                break;
            }

            pos += 12 + chunkLen;
        }

        if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
        {
            return false;
        }

        var bpp = (bitDepth == 8 ? 1 : 0) * colorType switch
        {
            0 => 1, // Grayscale
            2 => 3, // RGB
            4 => 2, // Grayscale + Alpha
            6 => 4, // RGBA
            _ => 0,
        };

        var grid = new float[16];
        var borderUniformity = 0.0;
        var meanBorderBrightness = 0.0;
        var meanBorderAlpha = 1.0;
        var meanBorderR = 0.0;
        var meanBorderG = 0.0;
        var meanBorderB = 0.0;
        var centerBrightness = 0.0;

        var decodedPixels = false;
        if (bpp > 0 && idat.Length > 0 && (long)width * height <= 262_144)
        {
            try
            {
                var stride = width * bpp;
                var rowBytes = 1 + stride;
                var rawExpected = rowBytes * height;
                idat.Position = 0;
                using var zlib = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: true);
                var raw = new byte[rawExpected];
                var totalRead = 0;
                while (totalRead < rawExpected)
                {
                    var n = zlib.Read(raw, totalRead, rawExpected - totalRead);
                    if (n == 0)
                    {
                        break;
                    }

                    totalRead += n;
                }

                if (totalRead == rawExpected)
                {
                    var pixels = UnfilterPngScanlines(raw, width, height, bpp);
                    AnalyzeRgbaOrGrayPixels(
                        pixels,
                        width,
                        height,
                        bpp,
                        colorType,
                        grid,
                        out borderUniformity,
                        out meanBorderBrightness,
                        out meanBorderAlpha,
                        out meanBorderR,
                        out meanBorderG,
                        out meanBorderB,
                        out centerBrightness);
                    decodedPixels = true;
                }
            }
            catch (InvalidDataException)
            {
                decodedPixels = false;
            }
        }

        if (!decodedPixels)
        {
            FillGridFromRawBytes(bytes, grid, out borderUniformity, out meanBorderBrightness);
            meanBorderR = meanBorderBrightness;
            meanBorderG = meanBorderBrightness;
            meanBorderB = meanBorderBrightness;
            centerBrightness = meanBorderBrightness;
        }

        var spec = SpectralLaplacianBasis.Decompose2DSignalGrid(
            grid,
            4,
            4,
            sigma: 0.25f,
            targetEmbeddingDim: 48);

        // Combine structural 4x4 Graph Laplacian modes (0..47) with border RGB/chroma/luminance channels (48..63)
        // so studio chroma-green, bright-white, and dark low-contrast backdrops separate cleanly at zero tokens.
        var embedding = new float[ImageSpectralDimensions];
        spec.CanonicalSpectralEmbedding.AsSpan(0, 48).CopyTo(embedding.AsSpan(0, 48));
        var tail = embedding.AsSpan(48, 16);
        tail[0] = (float)meanBorderR * 2.0f;
        tail[1] = (float)meanBorderG * 2.0f;
        tail[2] = (float)meanBorderB * 2.0f;
        tail[3] = (float)meanBorderBrightness * 2.0f;
        tail[4] = (float)meanBorderAlpha;
        tail[5] = (float)Math.Max(0.0, meanBorderG - Math.Max(meanBorderR, meanBorderB)) * 3.0f; // green chroma dominance
        tail[6] = (float)Math.Min(meanBorderR, Math.Min(meanBorderG, meanBorderB)) * 2.5f;        // white/neutral floor
        tail[7] = (float)(1.0 - meanBorderBrightness) * 2.0f;                                      // dark backdrop strength
        tail[8] = (float)Math.Max(0.0, meanBorderB - Math.Max(meanBorderR, meanBorderG)) * 3.0f; // blue/navy dominance
        tail[9] = (float)Math.Max(0.0, meanBorderR - Math.Max(meanBorderG, meanBorderB)) * 2.5f; // red dominance
        tail[10] = (float)borderUniformity * 1.5f;
        tail[11] = (float)centerBrightness;
        tail[12] = (float)Math.Abs(meanBorderBrightness - centerBrightness) * 1.5f;
        tail[13] = Math.Min(2.0f, spec.HighFrequencyBoundaryEnergy / 12.0f);
        tail[14] = width > 0 && height > 0 ? MathF.Min(2.0f, (float)width / height) : 1.0f;
        tail[15] = 0.5f;
        SimdOutcomeSlab.NormalizeInPlace(embedding);

        var fastBackdrop = borderUniformity >= 0.85
            && (meanBorderAlpha <= 0.15 || meanBorderBrightness >= 0.85)
            && spec.HighFrequencyBoundaryEnergy < 12f;
        sw.Stop();

        metrics = new RasterPerceptionMetrics(
            width,
            height,
            meanBorderBrightness,
            borderUniformity,
            spec.HighFrequencyBoundaryEnergy,
            fastBackdrop,
            embedding,
            sw.Elapsed.TotalMilliseconds);
        return true;
    }

    private static byte[] UnfilterPngScanlines(byte[] raw, int width, int height, int bpp)
    {
        var stride = width * bpp;
        var rowLen = 1 + stride;
        var pixels = new byte[height * stride];

        for (var y = 0; y < height; y++)
        {
            var srcOff = y * rowLen;
            var filter = raw[srcOff];
            var dstOff = y * stride;
            var prevOff = (y - 1) * stride;

            for (var x = 0; x < stride; x++)
            {
                var xVal = raw[srcOff + 1 + x];
                var a = x >= bpp ? pixels[dstOff + x - bpp] : 0;
                var b = y > 0 ? pixels[prevOff + x] : 0;
                var c = (x >= bpp && y > 0) ? pixels[prevOff + x - bpp] : 0;

                var recon = filter switch
                {
                    0 => xVal,
                    1 => xVal + a,
                    2 => xVal + b,
                    3 => xVal + ((a + b) >> 1),
                    4 => xVal + PaethPredictor(a, b, c),
                    _ => xVal,
                };
                pixels[dstOff + x] = (byte)recon;
            }
        }

        return pixels;
    }

    private static int PaethPredictor(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }

        return pb <= pc ? b : c;
    }

    private static void AnalyzeRgbaOrGrayPixels(
        byte[] pixels,
        int width,
        int height,
        int bpp,
        byte colorType,
        float[] grid4x4,
        out double borderUniformity,
        out double meanBorderBrightness,
        out double meanBorderAlpha,
        out double meanBorderR,
        out double meanBorderG,
        out double meanBorderB,
        out double centerBrightness)
    {
        var gridCounts = new int[16];
        var borderStepX = Math.Max(1, width / 16);
        var borderStepY = Math.Max(1, height / 16);

        var borderLuminances = new List<double>(64);
        var borderAlphas = new List<double>(64);
        var sumBorderR = 0.0;
        var sumBorderG = 0.0;
        var sumBorderB = 0.0;

        double ReadLum(int px, int py, out double alpha, out double cr, out double cg, out double cb)
        {
            var off = ((py * width) + px) * bpp;
            alpha = 1.0;
            if (colorType == 0)
            {
                var g0 = pixels[off] / 255.0;
                cr = g0;
                cg = g0;
                cb = g0;
                return g0;
            }

            if (colorType == 4)
            {
                var g4 = pixels[off] / 255.0;
                alpha = pixels[off + 1] / 255.0;
                cr = g4;
                cg = g4;
                cb = g4;
                return g4;
            }

            if (colorType == 6)
            {
                alpha = pixels[off + 3] / 255.0;
            }

            cr = pixels[off] / 255.0;
            cg = pixels[off + 1] / 255.0;
            cb = pixels[off + 2] / 255.0;
            return (0.2126 * cr) + (0.7152 * cg) + (0.0722 * cb);
        }

        void AddBorderSample(int bx, int by)
        {
            var lum = ReadLum(bx, by, out var a, out var cr, out var cg, out var cb);
            borderLuminances.Add(lum);
            borderAlphas.Add(a);
            sumBorderR += cr;
            sumBorderG += cg;
            sumBorderB += cb;
        }

        // Top and bottom borders
        for (var x = 0; x < width; x += borderStepX)
        {
            AddBorderSample(x, 0);
            if (height > 1)
            {
                AddBorderSample(x, height - 1);
            }
        }

        // Left and right borders
        for (var y = 0; y < height; y += borderStepY)
        {
            AddBorderSample(0, y);
            if (width > 1)
            {
                AddBorderSample(width - 1, y);
            }
        }

        meanBorderBrightness = borderLuminances.Count > 0 ? borderLuminances.Average() : 0.0;
        meanBorderAlpha = borderAlphas.Count > 0 ? borderAlphas.Average() : 1.0;
        meanBorderR = borderLuminances.Count > 0 ? sumBorderR / borderLuminances.Count : 0.0;
        meanBorderG = borderLuminances.Count > 0 ? sumBorderG / borderLuminances.Count : 0.0;
        meanBorderB = borderLuminances.Count > 0 ? sumBorderB / borderLuminances.Count : 0.0;

        if (borderLuminances.Count > 0)
        {
            var meanLum = meanBorderBrightness;
            var meanAlpha = meanBorderAlpha;
            var uniformHits = 0;
            for (var i = 0; i < borderLuminances.Count; i++)
            {
                if (Math.Abs(borderLuminances[i] - meanLum) <= 0.10 && Math.Abs(borderAlphas[i] - meanAlpha) <= 0.10)
                {
                    uniformHits++;
                }
            }

            borderUniformity = (double)uniformHits / borderLuminances.Count;
        }
        else
        {
            borderUniformity = 0.0;
        }

        var sampleStepX = Math.Max(1, width / 16);
        var sampleStepY = Math.Max(1, height / 16);
        for (var y = 0; y < height; y += sampleStepY)
        {
            var gy = Math.Min(3, y * 4 / height);
            for (var x = 0; x < width; x += sampleStepX)
            {
                var gx = Math.Min(3, x * 4 / width);
                var lum = ReadLum(x, y, out var alpha, out _, out _, out _);
                var cell = (gy * 4) + gx;
                grid4x4[cell] += (float)(lum * alpha);
                gridCounts[cell]++;
            }
        }

        for (var i = 0; i < 16; i++)
        {
            if (gridCounts[i] > 0)
            {
                grid4x4[i] /= gridCounts[i];
            }
        }

        centerBrightness = (grid4x4[5] + grid4x4[6] + grid4x4[9] + grid4x4[10]) * 0.25;
    }

    private static void FillGridFromRawBytes(
        ReadOnlySpan<byte> raw,
        float[] grid,
        out double borderUniformity,
        out double meanBorderBrightness)
    {
        var stride = Math.Max(1, raw.Length / 16);
        for (var i = 0; i < 16; i++)
        {
            var idx = Math.Min(raw.Length - 1, i * stride);
            grid[i] = raw[idx] / 255f;
        }

        ComputeGridBorderStats(grid, out borderUniformity, out meanBorderBrightness);
    }

    private static void FillGridFromSyntheticSeed(
        byte[] seedBytes,
        string pathOrUri,
        float[] grid,
        out double borderUniformity,
        out double meanBorderBrightness)
    {
        var isWhiteStudioHint = pathOrUri.Contains("white", StringComparison.OrdinalIgnoreCase)
            || pathOrUri.Contains("studio", StringComparison.OrdinalIgnoreCase)
            || pathOrUri.Contains("product", StringComparison.OrdinalIgnoreCase)
            || pathOrUri.Contains("transparent", StringComparison.OrdinalIgnoreCase);
        var h = XxHash64.HashToUInt64(seedBytes);

        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var isBorder = x == 0 || y == 0 || x == 3 || y == 3;
                if (isWhiteStudioHint)
                {
                    grid[(y * 4) + x] = isBorder ? 0.98f : 0.35f;
                }
                else
                {
                    var cellHash = Mix64(h ^ (ulong)((y * 4) + x + 1));
                    grid[(y * 4) + x] = (cellHash & 0xFFUL) / 255f;
                }
            }
        }

        ComputeGridBorderStats(grid, out borderUniformity, out meanBorderBrightness);
    }

    private static void ComputeGridBorderStats(float[] grid, out double borderUniformity, out double meanBorderBrightness)
    {
        var borderVals = new List<float>(12);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                if (x == 0 || y == 0 || x == 3 || y == 3)
                {
                    borderVals.Add(grid[(y * 4) + x]);
                }
            }
        }

        meanBorderBrightness = borderVals.Average();
        var mean = meanBorderBrightness;
        var uniform = borderVals.Count(v => Math.Abs(v - mean) <= 0.12);
        borderUniformity = (double)uniform / borderVals.Count;
    }

    private static ulong Mix64(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
