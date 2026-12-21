using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Geometry;

public static class SimdVectorMath
{
    public static void NormalizeInPlace(Span<float> vector)
    {
        if (vector.IsEmpty) { return; }
        var sumSq = 0f;
        for (var i = 0; i < vector.Length; i++) { sumSq += vector[i] * vector[i]; }
        if (sumSq <= 1e-12f) { return; }
        var inv = 1f / MathF.Sqrt(sumSq);
        for (var i = 0; i < vector.Length; i++) { vector[i] *= inv; }
    }

    public static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var len = Math.Min(a.Length, b.Length);
        if (len == 0) { return 0f; }
        float dot = 0f, na = 0f, nb = 0f;
        for (var i = 0; i < len; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        var denom = MathF.Sqrt(na * nb);
        return denom <= 1e-12f ? 0f : dot / denom;
    }
}

public sealed class ProcrustesGauge384
{
    public const int CanonicalDimensions = 384;
    public const string UniversalGaugeId = "dgi.procrustes384.landmarks.v1";

    private readonly ConcurrentDictionary<string, (int SourceDim, float[] Matrix)> _encoders = new(StringComparer.Ordinal);

    public static IReadOnlyList<string> UniversalLandmarksV1 { get; } =
    [
        "Two waves interfere constructively when their phases align.",
        "Measure the temperature gradient across the metal boundary.",
        "Compare the structural difference between two immutable snapshots.",
        "Compute the shortest path through a weighted directed graph.",
        "Verify cryptographic hash integrity before storing a block.",
        "Cancel the previous constraint and apply the new threshold.",
        "Group recurring co-activated elements into a higher-level pattern.",
        "Suppress noisy hub connections that fire on unrelated inputs.",
        "Align heterogeneous vector subspaces using orthogonal landmarks.",
        "Consolidate verified inference rules while pruning stale links.",
        "Translate structured data between two independent schemas.",
        "Track causal dependencies across sequential transformation steps.",
        "Normalize vectors onto the unit hypersphere before dot product.",
        "Restore system state from an earlier content-addressed checkpoint.",
        "Identify callers and dependents of a named symbol in source text.",
        "Balance resource allocation under bounded thermal and memory budgets.",
    ];

    public void CalibrateEncoder(
        string encoderId,
        IReadOnlyList<float[]> encoderLandmarkVectors,
        IReadOnlyList<float[]>? referenceLandmarkVectors = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encoderId);
        ArgumentNullException.ThrowIfNull(encoderLandmarkVectors);
        var refs = referenceLandmarkVectors ?? BuildDeterministicReferenceLandmarks(encoderLandmarkVectors.Count);
        if (encoderLandmarkVectors.Count == 0 || encoderLandmarkVectors.Count != refs.Count)
        {
            throw new ArgumentException("Encoder and reference landmark counts must match and be non-empty.");
        }

        var srcDim = encoderLandmarkVectors[0].Length;
        var proj = FitNormalizedCrossProjection(encoderLandmarkVectors, refs, srcDim);
        _encoders[encoderId] = (srcDim, proj);
    }

    public float[] ProjectToGauge(string? encoderId, ReadOnlySpan<float> rawVector)
    {
        if (rawVector.IsEmpty) { return []; }
        if (!string.IsNullOrWhiteSpace(encoderId)
            && _encoders.TryGetValue(encoderId, out var cal)
            && cal.SourceDim == rawVector.Length)
        {
            return MultiplyAndNormalize(rawVector, cal.Matrix);
        }

        return ResizeAndNormalize(rawVector);
    }

    public static IReadOnlyList<float[]> BuildDeterministicReferenceLandmarks(int count)
    {
        var list = new float[count][];
        for (var k = 0; k < count; k++)
        {
            var text = UniversalLandmarksV1[k % UniversalLandmarksV1.Count] + "#" + k;
            list[k] = DeterministicUnitVector(text);
        }

        return list;
    }

    public static float[] DeterministicUnitVector(string seedText, int dimensions = CanonicalDimensions)
    {
        var vec = new float[dimensions];
        var bytes = Encoding.UTF8.GetBytes(seedText);
        Span<byte> hash = stackalloc byte[32];
        for (var offset = 0; offset < dimensions; offset += 8)
        {
            _ = SHA256.HashData([.. bytes, (byte)(offset & 0xFF), (byte)((offset >> 8) & 0xFF)], hash);
            for (var j = 0; j < 8 && (offset + j) < dimensions; j++)
            {
                var raw = BitConverter.ToInt32(hash.Slice(j * 4, 4));
                vec[offset + j] = raw / (float)int.MaxValue;
            }
        }

        SimdVectorMath.NormalizeInPlace(vec);
        return vec;
    }

    private static float[] FitNormalizedCrossProjection(
        IReadOnlyList<float[]> srcVectors,
        IReadOnlyList<float[]> refVectors,
        int srcDim)
    {
        var matrix = new float[srcDim * CanonicalDimensions];
        for (var k = 0; k < srcVectors.Count; k++)
        {
            var x = (float[])srcVectors[k].Clone();
            var y = ResizeAndNormalize(refVectors[k]);
            SimdVectorMath.NormalizeInPlace(x);
            for (var i = 0; i < srcDim; i++)
            {
                var row = i * CanonicalDimensions;
                for (var j = 0; j < CanonicalDimensions; j++)
                {
                    matrix[row + j] += x[i] * y[j];
                }
            }
        }

        OrthonormalizeColumns(matrix, srcDim, CanonicalDimensions);
        return matrix;
    }

    private static void OrthonormalizeColumns(float[] matrix, int rows, int cols)
    {
        var limit = Math.Min(rows, cols);
        for (var c = 0; c < limit; c++)
        {
            for (var prev = 0; prev < c; prev++)
            {
                var dot = 0f;
                for (var r = 0; r < rows; r++) { dot += matrix[(r * cols) + c] * matrix[(r * cols) + prev]; }
                for (var r = 0; r < rows; r++) { matrix[(r * cols) + c] -= dot * matrix[(r * cols) + prev]; }
            }

            var normSq = 0f;
            for (var r = 0; r < rows; r++) { var v = matrix[(r * cols) + c]; normSq += v * v; }
            if (normSq > 1e-12f)
            {
                var inv = 1f / MathF.Sqrt(normSq);
                for (var r = 0; r < rows; r++) { matrix[(r * cols) + c] *= inv; }
            }
        }
    }

    private static float[] MultiplyAndNormalize(ReadOnlySpan<float> src, float[] matrix)
    {
        var normSrc = src.ToArray();
        SimdVectorMath.NormalizeInPlace(normSrc);
        var dst = new float[CanonicalDimensions];
        for (var i = 0; i < normSrc.Length; i++)
        {
            var xi = normSrc[i];
            if (MathF.Abs(xi) <= 1e-9f) { continue; }
            var row = i * CanonicalDimensions;
            for (var j = 0; j < CanonicalDimensions; j++) { dst[j] += xi * matrix[row + j]; }
        }

        SimdVectorMath.NormalizeInPlace(dst);
        return dst;
    }

    private static float[] ResizeAndNormalize(ReadOnlySpan<float> raw)
    {
        var dst = new float[CanonicalDimensions];
        for (var i = 0; i < raw.Length; i++) { dst[i % CanonicalDimensions] += raw[i]; }
        SimdVectorMath.NormalizeInPlace(dst);
        return dst;
    }
}
