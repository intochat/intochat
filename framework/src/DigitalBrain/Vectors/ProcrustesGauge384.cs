using System.Collections.Concurrent;
using System.Numerics.Tensors;

namespace DigitalBrain.Vectors;

public sealed class ProcrustesGauge384
{
    public const int CanonicalDimensions = 384;

    private readonly int _targetDim;
    private readonly ConcurrentDictionary<string, (int SourceDim, float[] Matrix)> _calibrated = new(StringComparer.Ordinal);

    public ProcrustesGauge384(int targetDimensions = CanonicalDimensions)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(targetDimensions, 0);
        _targetDim = targetDimensions;
    }

    public int TargetDimensions => _targetDim;

    public static IReadOnlyList<string> DefaultAnchorCorpus { get; } =
    [
        "Two waves interfere constructively when their phases align.",
        "Measure the temperature gradient across the metal boundary.",
        "Compare the structural difference between two immutable snapshots.",
        "Compute the shortest path through a weighted directed graph.",
        "Separate high-frequency edges from a smooth uniform background.",
        "Verify cryptographic hash integrity before storing a block.",
        "Archive the timestamped observation with its environmental context.",
        "Cancel the previous constraint and apply the new threshold.",
        "Group recurring co-activated elements into a higher-level pattern.",
        "Suppress noisy hub connections that fire on unrelated inputs.",
        "Align heterogeneous vector subspaces using orthogonal landmarks.",
        "Consolidate verified inference rules while pruning stale links.",
        "Detect anomalous vibration in the rotating mechanical assembly.",
        "Schedule recurring background consolidation during idle cycles.",
        "Translate structured data between two independent schemas.",
        "Evaluate a pure deterministic rule against local context bindings.",
        "Track causal dependencies across sequential transformation steps.",
        "Normalize vectors onto the unit hypersphere before dot product.",
        "Estimate fractal dimension across multiple spatial scales.",
        "Restore system state from an earlier content-addressed checkpoint.",
        "Filter incoming signals by spectral energy and semantic proximity.",
        "Identify callers and dependents of a named symbol in source text.",
        "Transcribe spoken audio segments into timestamped text entries.",
        "Balance resource allocation under bounded thermal and memory budgets.",
    ];

    public void CalibrateEncoder(
        string modelId,
        IReadOnlyList<float[]> encoderAnchorVectors,
        IReadOnlyList<float[]> referenceAnchorVectors)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(encoderAnchorVectors);
        ArgumentNullException.ThrowIfNull(referenceAnchorVectors);
        if (encoderAnchorVectors.Count == 0 || encoderAnchorVectors.Count != referenceAnchorVectors.Count)
        {
            throw new ArgumentException("Encoder and reference anchor vector counts must be non-empty and equal.");
        }

        var srcDim = encoderAnchorVectors[0].Length;
        if (srcDim <= 0) { throw new ArgumentException("Source anchor dimension must be positive."); }
        var m = AccumulateCrossCovariance(encoderAnchorVectors, referenceAnchorVectors, srcDim);
        _calibrated[modelId] = (srcDim, JacobiSvdSolver.SolveOrthogonalProcrustes(m, srcDim, _targetDim));
    }

    public bool IsCalibrated(string modelId) => _calibrated.ContainsKey(modelId);

    public EmbeddingVector ProjectToEmbedding(string? modelId, ReadOnlySpan<float> vector)
        => EmbeddingVector.FromOwnedArray(VectorSpaceId.Canonical384, Project(modelId, vector));

    public float[] Project(string? modelId, ReadOnlySpan<float> vector)
    {
        if (vector.IsEmpty) { return []; }
        if (!string.IsNullOrWhiteSpace(modelId)
            && _calibrated.TryGetValue(modelId, out var cal)
            && cal.SourceDim == vector.Length)
        {
            return ApplyCalibratedMatrix(vector, cal.Matrix);
        }

        return ProjectDeterministic(vector, _targetDim);
    }

    public static float[] ProjectDeterministic(ReadOnlySpan<float> input, int targetDim = CanonicalDimensions)
    {
        if (input.IsEmpty) { return []; }
        var normIn = input.ToArray();
        NormalizeInPlace(normIn);
        if (normIn.Length == targetDim) { return normIn; }

        var output = new float[targetDim];
        const float scale = 0.5f;
        for (var i = 0; i < normIn.Length; i++)
        {
            var val = normIn[i];
            if (MathF.Abs(val) <= 1e-9f) { continue; }
            var h = Mix64(((ulong)i * 0x9E3779B97F4A7C15UL) + (ulong)targetDim);
            for (var r = 0; r < 4; r++)
            {
                output[(int)((h >> (r * 15)) % (uint)targetDim)] += val * (((h >> (60 + r)) & 1UL) == 0UL ? scale : -scale);
            }
        }

        NormalizeInPlace(output);
        return output;
    }

    private double[] AccumulateCrossCovariance(
        IReadOnlyList<float[]> encoderAnchors,
        IReadOnlyList<float[]> referenceAnchors,
        int srcDim)
    {
        var m = new double[srcDim * _targetDim];
        for (var k = 0; k < encoderAnchors.Count; k++)
        {
            var xRaw = encoderAnchors[k];
            if (xRaw.Length != srcDim) { throw new ArgumentException("All source anchor vectors must share the same dimension."); }
            var x = (float[])xRaw.Clone();
            NormalizeInPlace(x);
            var y = ProjectDeterministic(referenceAnchors[k], _targetDim);
            for (var i = 0; i < srcDim; i++)
            {
                var xi = (double)x[i];
                for (var j = 0; j < _targetDim; j++) { m[(i * _targetDim) + j] += xi * y[j]; }
            }
        }

        return m;
    }

    private float[] ApplyCalibratedMatrix(ReadOnlySpan<float> vector, float[] mat)
    {
        var srcNorm = vector.ToArray();
        NormalizeInPlace(srcNorm);
        var outVec = new float[_targetDim];
        for (var i = 0; i < srcNorm.Length; i++)
        {
            var xi = srcNorm[i];
            if (MathF.Abs(xi) <= 1e-9f) { continue; }
            var row = mat.AsSpan(i * _targetDim, _targetDim);
            TensorPrimitives.MultiplyAdd(row, xi, outVec, outVec);
        }

        NormalizeInPlace(outVec);
        return outVec;
    }

    private static void NormalizeInPlace(Span<float> vector)
    {
        var norm = TensorPrimitives.Norm(vector);
        if (norm > 1e-12f)
        {
            TensorPrimitives.Divide(vector, norm, vector);
        }
    }

    private static ulong Mix64(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
