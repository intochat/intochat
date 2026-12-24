using System.Numerics.Tensors;

namespace IntoChat.Modules.AI.Memory;

internal static class EmbeddingGuard
{
    public const int CanonicalDimensions = 384;

    public static float[] Normalize(ReadOnlySpan<float> vector)
    {
        if (vector.IsEmpty) { return []; }
        var copy = vector.ToArray();
        NormalizeInPlace(copy);
        return copy;
    }

    public static float[] FitToDimensions(ReadOnlySpan<float> vector, int targetDim = CanonicalDimensions)
    {
        if (vector.IsEmpty) { return []; }
        if (vector.Length == targetDim) { return Normalize(vector); }
        var folded = new float[targetDim];
        for (var i = 0; i < vector.Length; i++) { folded[i % targetDim] += vector[i]; }
        NormalizeInPlace(folded);
        return folded;
    }

    public static void NormalizeInPlace(Span<float> vector)
    {
        if (vector.IsEmpty) { return; }
        var norm = TensorPrimitives.Norm(vector);
        if (norm > 1e-6f) { TensorPrimitives.Divide(vector, norm, vector); }
    }

    public static float[] ComputeWeightedCentroid(IReadOnlyList<(float[] Vector, float Weight)> vectors, int targetDim = CanonicalDimensions)
    {
        var sum = new float[targetDim];
        var totalWeight = 0f;
        foreach (var (vec, weight) in vectors)
        {
            if (vec is not { Length: > 0 } || weight <= 0f) { continue; }
            var aligned = FitToDimensions(vec, targetDim);
            for (var d = 0; d < targetDim; d++) { sum[d] += aligned[d] * weight; }
            totalWeight += weight;
        }
        if (totalWeight <= 1e-9f) { return []; }
        TensorPrimitives.Divide(sum, totalWeight, sum);
        NormalizeInPlace(sum);
        return sum;
    }
}
