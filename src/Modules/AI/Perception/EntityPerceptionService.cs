using System.Diagnostics;
using System.Numerics.Tensors;

namespace IntoChat.OS.Modules.AI.Perception;

public readonly record struct RasterPerceptionMetrics(
    int Width,
    int Height,
    double MeanBorderBrightness,
    double BorderUniformity,
    double EdgeEnergy,
    bool FastBackdropCandidate,
    float[] SpectralVector,
    double ElapsedMs);

public sealed class EntityPerceptionService
{
    public const string ImageSpectralRepresentation = "image-spectral-64";
    public const string CodeStackRepresentation = "code-stack-768";
    public const int ImageSpectralDimensions = 64;
    public const int CodeStackDimensions = 768;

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

        return ExtractQuotedImagePath(trimmed) ?? ExtractTokenImagePath(trimmed);
    }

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
        => ImageSpectralSampler.Inspect(imagePathOrUri, ExtractImageSource(imagePathOrUri));

    public Task<EntityPerceptionVector> InspectCodeTaskAsync(string workspacePath, string prompt, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var sw = Stopwatch.StartNew();
        var sdks = new HashSet<string>(StringComparer.Ordinal);
        var normalizedPrompt = prompt ?? string.Empty;
        WorkspaceSpectralBuilder.DetectSdksFromText(normalizedPrompt, sdks);

        var (csprojCount, hasPubspec) = WorkspaceSpectralBuilder.ScanWorkspaceManifests(workspacePath, sdks, ct);
        if (hasPubspec)
        {
            sdks.Add("Flutter");
        }

        var estimatedFanOut = WorkspaceSpectralBuilder.EstimateFileFanOut(normalizedPrompt, csprojCount);
        var orderedSdks = sdks.OrderBy(static s => s, StringComparer.Ordinal).ToArray();
        var vec = WorkspaceSpectralBuilder.BuildCodeStack768Vector(normalizedPrompt, orderedSdks, estimatedFanOut);
        sw.Stop();

        return Task.FromResult(new EntityPerceptionVector(
            Representation: CodeStackRepresentation,
            Vector: vec,
            ElapsedMs: sw.Elapsed.TotalMilliseconds,
            FastBackdropCandidate: false,
            DetectedSdks: orderedSdks,
            EstimatedFileFanOut: estimatedFanOut));
    }

    internal static void NormalizeUnitL2(Span<float> vector)
    {
        var norm = TensorPrimitives.Norm(vector);
        if (norm > 1e-6f)
        {
            TensorPrimitives.Divide(vector, norm, vector);
        }
    }

    private static string? ExtractQuotedImagePath(string trimmed)
    {
        for (var qIdx = 0; qIdx < trimmed.Length; qIdx++)
        {
            var quote = trimmed[qIdx];
            if (quote is not '\'' and not '"')
            {
                continue;
            }

            var closeIdx = trimmed.IndexOf(quote, qIdx + 1);
            if (closeIdx <= qIdx + 1)
            {
                continue;
            }

            var candidate = trimmed[(qIdx + 1)..closeIdx].Trim();
            if (HasImageExtension(candidate) && File.Exists(candidate))
            {
                return candidate;
            }

            qIdx = closeIdx;
        }

        return null;
    }

    private static string? ExtractTokenImagePath(string trimmed)
    {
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
}
