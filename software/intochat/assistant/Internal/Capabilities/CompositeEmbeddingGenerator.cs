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

    public async ValueTask<float[]?[]> GetOrEmbedBatchCachedAsync(
        IReadOnlyList<string> cacheKeys,
        IReadOnlyList<string> texts,
        CancellationToken ct = default)
    {
        var results = new float[]?[cacheKeys.Count];
        if (primaryOnnx is null || cacheKeys.Count == 0)
        {
            return results;
        }

        var missingIndices = new List<int>();
        var missingTexts = new List<string>();
        for (var i = 0; i < cacheKeys.Count; i++)
        {
            if (_cache.TryGetValue(cacheKeys[i], out var cached))
            {
                results[i] = cached;
            }
            else if (!string.IsNullOrWhiteSpace(texts[i]))
            {
                missingIndices.Add(i);
                missingTexts.Add(texts[i]);
            }
        }

        if (missingTexts.Count == 0)
        {
            return results;
        }

        var generated = await GenerateAsync(missingTexts, cancellationToken: ct);
        for (var i = 0; i < missingIndices.Count && i < generated.Count; i++)
        {
            var idx = missingIndices[i];
            var vec = generated[i].Vector.ToArray();
            results[idx] = vec;
            if (!IsZeroVector(vec))
            {
                if (_cache.Count >= MaxCacheEntries)
                {
                    _cache.Clear();
                }

                _cache[cacheKeys[idx]] = vec;
            }
        }

        return results;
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
        var inputs = values as IReadOnlyList<string> ?? [.. values];
        var results = new Embedding<float>[inputs.Count];
        if (inputs.Count == 0)
        {
            return [];
        }

        var nonEmptyIndices = new List<int>(inputs.Count);
        var nonEmptyTexts = new List<string>(inputs.Count);
        for (var i = 0; i < inputs.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(inputs[i]))
            {
                results[i] = new Embedding<float>(new float[Dimensions]);
            }
            else
            {
                nonEmptyIndices.Add(i);
                nonEmptyTexts.Add(inputs[i]);
            }
        }

        if (primaryOnnx is not null && nonEmptyTexts.Count > 0)
        {
            try
            {
                var generated = await primaryOnnx.GenerateAsync(
                    nonEmptyTexts,
                    options ?? new EmbeddingGenerationOptions { Dimensions = Dimensions },
                    cancellationToken);
                for (var i = 0; i < nonEmptyIndices.Count; i++)
                {
                    var slot = nonEmptyIndices[i];
                    var vec = i < generated.Count && !generated[i].Vector.IsEmpty && !IsZeroVector(generated[i].Vector.Span)
                        ? NormalizeToDimensions(generated[i].Vector.Span)
                        : new float[Dimensions];
                    results[slot] = new Embedding<float>(vec);
                }

                return [.. results];
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _ = ex;
            }
        }

        for (var i = 0; i < nonEmptyIndices.Count; i++)
        {
            results[nonEmptyIndices[i]] = new Embedding<float>(new float[Dimensions]);
        }

        return [.. results];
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
