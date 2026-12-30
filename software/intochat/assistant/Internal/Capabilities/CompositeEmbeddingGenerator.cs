using System.Collections.Concurrent;
using System.Numerics.Tensors;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Capabilities;

/// <summary>
/// Honest embedding chain implementing MEAI <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/>:
/// 1. Local CPU ONNX <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> when hydrated with model + tokenizer.
/// 2. Zero-vector fallback so hybrid search cleanly switches to lexical scoring (no fake FNV-1a hashes).
/// </summary>
internal sealed class CompositeEmbeddingGenerator(
    IEmbeddingGenerator<string, Embedding<float>>? primaryOnnx = null)
    : IEmbeddingGenerator<string, Embedding<float>>
{
    public const int Dimensions = 256;
    private const int MaxCacheEntries = 2048;

    private readonly ConcurrentDictionary<string, float[]> _cache = new(StringComparer.Ordinal);

    public bool HasModel => primaryOnnx is not null;

    public async ValueTask<float[]> GetOrEmbedCachedAsync(string cacheKey, string text, CancellationToken ct = default)
    {
        if (primaryOnnx is null || string.IsNullOrWhiteSpace(text))
        {
            return new float[Dimensions];
        }

        if (_cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var vec = await EmbedAsync(text, ct);
        if (!IsZeroVector(vec))
        {
            if (_cache.Count >= MaxCacheEntries)
            {
                _cache.Clear();
            }

            _cache[cacheKey] = vec;
        }

        return vec;
    }

    public async ValueTask<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new float[Dimensions];
        }

        if (primaryOnnx is not null)
        {
            try
            {
                var generated = await primaryOnnx.GenerateAsync(
                    [text],
                    new EmbeddingGenerationOptions { Dimensions = Dimensions },
                    ct);
                if (generated.Count > 0 && !generated[0].Vector.IsEmpty && !IsZeroVector(generated[0].Vector.Span))
                {
                    return NormalizeToDimensions(generated[0].Vector.Span);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        return new float[Dimensions];
    }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var list = new List<Embedding<float>>();
        foreach (var value in values)
        {
            var vec = await EmbedAsync(value, cancellationToken).ConfigureAwait(false);
            list.Add(new Embedding<float>(vec));
        }

        return [.. list];
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : primaryOnnx?.GetService(serviceType, serviceKey);

    public void Dispose() { }

    public static bool IsZeroVector(ReadOnlySpan<float> vector)
    {
        for (var i = 0; i < vector.Length; i++)
        {
            if (vector[i] != 0f)
            {
                return false;
            }
        }

        return true;
    }

    private static float[] NormalizeToDimensions(ReadOnlySpan<float> input)
    {
        var result = new float[Dimensions];
        var len = Math.Min(input.Length, Dimensions);
        input[..len].CopyTo(result);
        var norm = TensorPrimitives.Norm(result);
        if (norm > 1e-6f)
        {
            TensorPrimitives.Divide(result, norm, result);
        }

        return result;
    }
}
