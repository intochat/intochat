using System.Collections.Concurrent;
using DigitalBrain.Decisions;

namespace DigitalBrain.Graph;

public sealed class ProcrustesCompassAligner
{
    public const int CanonicalDimensions = 384;

    private readonly int _targetDim;
    private readonly ConcurrentDictionary<string, (int SourceDim, float[] Matrix)> _calibratedProjections = new(StringComparer.Ordinal);

    public ProcrustesCompassAligner(int targetDimensions = CanonicalDimensions)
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

    public void CalibrateEncoder(string modelId, IReadOnlyList<float[]> encoderAnchorVectors, IReadOnlyList<float[]> referenceAnchorVectors)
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
        _calibratedProjections[modelId] = (srcDim, JacobiSvdSolver.SolveOrthogonalProcrustes(m, srcDim, _targetDim));
    }

    private double[] AccumulateCrossCovariance(IReadOnlyList<float[]> encoderAnchors, IReadOnlyList<float[]> referenceAnchors, int srcDim)
    {
        var m = new double[srcDim * _targetDim];
        for (var k = 0; k < encoderAnchors.Count; k++)
        {
            var xRaw = encoderAnchors[k];
            if (xRaw.Length != srcDim) { throw new ArgumentException("All source anchor vectors must share the same dimension."); }
            var x = (float[])xRaw.Clone();
            VectorKernels.NormalizeInPlace(x);
            var y = ProjectToCanonicalReference(referenceAnchors[k], _targetDim);
            for (var i = 0; i < srcDim; i++)
            {
                var xi = (double)x[i];
                for (var j = 0; j < _targetDim; j++) { m[(i * _targetDim) + j] += xi * y[j]; }
            }
        }
        return m;
    }

    public bool IsCalibrated(string modelId) => _calibratedProjections.ContainsKey(modelId);

    public float[] Project(string? modelId, ReadOnlySpan<float> vector)
    {
        if (vector.IsEmpty) { return []; }
        if (!string.IsNullOrWhiteSpace(modelId) && _calibratedProjections.TryGetValue(modelId, out var cal) && cal.SourceDim == vector.Length)
        {
            return ApplyCalibratedMatrix(vector, cal.Matrix);
        }
        return ProjectToCanonicalReference(vector, _targetDim);
    }

    private float[] ApplyCalibratedMatrix(ReadOnlySpan<float> vector, float[] mat)
    {
        var srcNorm = vector.ToArray();
        VectorKernels.NormalizeInPlace(srcNorm);
        var outVec = new float[_targetDim];
        for (var i = 0; i < srcNorm.Length; i++)
        {
            var xi = srcNorm[i];
            if (MathF.Abs(xi) <= 1e-9f) { continue; }
            var rowOff = i * _targetDim;
            for (var j = 0; j < _targetDim; j++) { outVec[j] += xi * mat[rowOff + j]; }
        }
        VectorKernels.NormalizeInPlace(outVec);
        return outVec;
    }

    public float[] ComputeAlignedCentroid(IReadOnlyList<(string? ModelId, float[] Vector, float Weight)> compassVectors)
    {
        ArgumentNullException.ThrowIfNull(compassVectors);
        var sum = new float[_targetDim];
        var totalWeight = 0f;
        foreach (var (modelId, vec, weight) in compassVectors)
        {
            if (vec is not { Length: > 0 } || weight <= 0f) { continue; }
            var aligned = Project(modelId, vec);
            for (var d = 0; d < _targetDim; d++) { sum[d] += aligned[d] * weight; }
            totalWeight += weight;
        }
        if (totalWeight <= 1e-9f) { return []; }
        var inv = 1f / totalWeight;
        for (var d = 0; d < _targetDim; d++) { sum[d] *= inv; }
        VectorKernels.NormalizeInPlace(sum);
        return sum;
    }

    public float[] ComputeAlignedCentroid(IReadOnlyList<float[]> rawVectors)
    {
        ArgumentNullException.ThrowIfNull(rawVectors);
        var named = new List<(string?, float[], float)>(rawVectors.Count);
        foreach (var v in rawVectors)
        {
            if (v is not { Length: > 0 }) { continue; }
            string? matchedModel = null;
            foreach (var (k, cal) in _calibratedProjections) { if (cal.SourceDim == v.Length) { matchedModel = k; break; } }
            named.Add((matchedModel, v, 1f));
        }
        return ComputeAlignedCentroid(named);
    }

    public static float[] ProjectOrthogonalDeterministic(ReadOnlySpan<float> input, int targetDim)
        => ProjectToCanonicalReference(input, targetDim);

    private static float[] ProjectToCanonicalReference(ReadOnlySpan<float> input, int targetDim)
    {
        if (input.IsEmpty) { return []; }
        if (input.Length == targetDim) { var copy = input.ToArray(); VectorKernels.NormalizeInPlace(copy); return copy; }
        var normIn = input.ToArray();
        VectorKernels.NormalizeInPlace(normIn);
        var output = new float[targetDim];
        const float scale = 0.5f;
        for (var i = 0; i < normIn.Length; i++)
        {
            var val = normIn[i];
            if (MathF.Abs(val) <= 1e-9f) { continue; }
            var h = Mix64((ulong)i * 0x9E3779B97F4A7C15UL + (ulong)targetDim);
            for (var r = 0; r < 4; r++) { output[(int)((h >> (r * 15)) % (uint)targetDim)] += val * (((h >> (60 + r)) & 1UL) == 0UL ? scale : -scale); }
        }
        VectorKernels.NormalizeInPlace(output);
        return output;
    }

    private static ulong Mix64(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
