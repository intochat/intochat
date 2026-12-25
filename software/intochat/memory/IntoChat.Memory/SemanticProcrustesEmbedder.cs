using System.Net.Http.Json;
using System.Numerics.Tensors;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Http;
using Microsoft.Extensions.Options;

namespace IntoChat.Memory;

internal sealed class SemanticProcrustesEmbedder : IMemoryEmbedder, IDisposable
{
    public const int TargetDimensions = DeterministicMemoryEmbedder.Dimensions;

    private readonly string? _endpoint;
    private readonly string _model;
    private readonly HttpClient? _httpClient;
    private readonly bool _ownsHttpClient;

    public SemanticProcrustesEmbedder(
        IOptions<MemoryOptions>? options = null,
        HttpClient? httpClient = null)
    {
        var opts = options?.Value ?? new MemoryOptions();
        _endpoint = string.IsNullOrWhiteSpace(opts.EmbeddingEndpoint) ? null : opts.EmbeddingEndpoint.TrimEnd('/');
        _model = string.IsNullOrWhiteSpace(opts.EmbeddingModel) ? "text-embedding-3-small" : opts.EmbeddingModel.Trim();

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else if (_endpoint is not null)
        {
            _httpClient = Egress.OwnedClient(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
            _httpClient.Timeout = TimeSpan.FromSeconds(10);
            _ownsHttpClient = true;
        }
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text))
        {
            return new float[TargetDimensions];
        }

        if (_endpoint is null || _httpClient is null)
        {
            return DeterministicMemoryEmbedder.Embed(text);
        }

        try
        {
            var url = _endpoint.EndsWith("/embeddings", StringComparison.OrdinalIgnoreCase)
                ? _endpoint
                : $"{_endpoint}/embeddings";
            var request = new EmbeddingApiRequest(_model, text);
            using var response = await _httpClient.PostAsJsonAsync(
                url,
                request,
                SemanticEmbedderJsonContext.Default.EmbeddingApiRequest,
                ct);
            if (!response.IsSuccessStatusCode)
            {
                return DeterministicMemoryEmbedder.Embed(text);
            }

            var payload = await response.Content.ReadFromJsonAsync(
                SemanticEmbedderJsonContext.Default.EmbeddingApiResponse,
                ct);
            var raw = payload?.Data is { Length: > 0 } ? payload.Data[0].Embedding : null;
            if (raw is null || raw.Length == 0)
            {
                return DeterministicMemoryEmbedder.Embed(text);
            }

            return ProjectToTargetDimensions(raw);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return DeterministicMemoryEmbedder.Embed(text);
        }
    }

    public static float[] ProjectToTargetDimensions(ReadOnlySpan<float> source)
    {
        var result = new float[TargetDimensions];
        if (source.Length == 0)
        {
            return result;
        }

        if (source.Length == TargetDimensions)
        {
            source.CopyTo(result);
        }
        else
        {
            // Deterministic orthogonal-like Johnson-Lindenstrauss / Procrustes projection to 384-D.
            var scale = 1.0f / MathF.Sqrt(Math.Max(1, source.Length / TargetDimensions));
            for (var i = 0; i < source.Length; i++)
            {
                var h = SplitMix64((ulong)i + 0x9E3779B97F4A7C15UL);
                var bucket = (int)(h % TargetDimensions);
                var sign = ((h >> 32) & 1UL) == 0 ? 1.0f : -1.0f;
                result[bucket] += source[i] * sign * scale;
            }
        }

        NormalizeInPlace(result);
        return result;
    }

    private static void NormalizeInPlace(float[] vector)
    {
        var norm = TensorPrimitives.Norm(vector);
        if (norm > 1e-6f)
        {
            TensorPrimitives.Divide(vector, norm, vector);
        }
    }

    private static ulong SplitMix64(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient?.Dispose();
        }
    }
}

internal sealed record EmbeddingApiRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("input")] string Input);

internal sealed record EmbeddingApiResponse(
    [property: JsonPropertyName("data")] EmbeddingApiData[]? Data);

internal sealed record EmbeddingApiData(
    [property: JsonPropertyName("embedding")] float[]? Embedding);

[JsonSerializable(typeof(EmbeddingApiRequest))]
[JsonSerializable(typeof(EmbeddingApiResponse))]
internal sealed partial class SemanticEmbedderJsonContext : JsonSerializerContext;
