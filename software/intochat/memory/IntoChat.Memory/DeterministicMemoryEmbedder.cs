using System.Numerics.Tensors;
using System.Text;

namespace IntoChat.Memory;

public interface IMemoryEmbedder
{
    Task<float[]> EmbedAsync(string text, CancellationToken ct = default);
}

internal sealed class DeterministicMemoryEmbedder : IMemoryEmbedder
{
    public const int Dimensions = 384;

    public Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Embed(text));
    }

    public static float[] Embed(string? text)
    {
        var vector = new float[Dimensions];
        if (string.IsNullOrWhiteSpace(text))
        {
            return vector;
        }

        foreach (var token in Tokenize(text.ToLowerInvariant()))
        {
            AccumulateFeature(vector, "w:" + token, 2.0f);
            var padded = $"<{token}>";
            for (var n = 3; n <= 4 && padded.Length >= n; n++)
            {
                for (var i = 0; i <= padded.Length - n; i++)
                {
                    AccumulateFeature(vector, padded.Substring(i, n), 0.75f);
                }
            }
        }

        var norm = TensorPrimitives.Norm(vector);
        if (norm > 1e-6f)
        {
            TensorPrimitives.Divide(vector, norm, vector);
        }

        return vector;
    }

    private static IEnumerable<string> Tokenize(string text)
        => text.Split(
            [' ', '\t', '\r', '\n', ',', '.', ':', ';', '!', '?', '/', '\\', '-', '_', '(', ')', '[', ']', '{', '}', '"', '\''],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void AccumulateFeature(float[] vector, string feature, float weight)
    {
        var hash = Fnv1a64(feature);
        var index = (int)(hash % (ulong)vector.Length);
        var sign = ((hash >> 32) & 1UL) == 0 ? 1.0f : -1.0f;
        vector[index] += sign * weight;
    }

    private static ulong Fnv1a64(string text)
    {
        var hash = 14695981039346656037UL;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }

        return hash;
    }
}
