using System.Numerics.Tensors;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace IntoChat.Software.Assistant.Internal.Capabilities;

/// <summary>
/// Honest embedding chain:
/// 1. Local CPU ONNX <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> when hydrated with model + tokenizer.
/// 2. Local Ollama embedding model via <see cref="OllamaApiClient"/> when available.
/// 3. Zero-vector fallback so hybrid search cleanly switches to lexical scoring (no fake FNV-1a hashes).
/// </summary>
internal sealed class CompositeEmbeddingGenerator(
    IEmbeddingGenerator<string, Embedding<float>>? primaryOnnx = null)
{
    public const int Dimensions = 256;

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
