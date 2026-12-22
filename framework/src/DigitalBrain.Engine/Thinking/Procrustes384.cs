using System.Collections.Concurrent;

namespace DigitalBrain.Engine.Thinking;

public sealed class Procrustes384
{
    public const int CanonicalDimensions = ProcrustesLandmarks.CanonicalDimensions;

    private readonly ConcurrentDictionary<string, (int SourceDim, float[] Matrix)> _calibrated = new(StringComparer.Ordinal);

    public void CalibrateEncoder(string encoderId, IReadOnlyList<float[]> landmarkEmbeddings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encoderId);
        ArgumentNullException.ThrowIfNull(landmarkEmbeddings);
        if (landmarkEmbeddings.Count != ProcrustesLandmarks.LandmarkCount)
        {
            throw new ArgumentException($"Expected exactly {ProcrustesLandmarks.LandmarkCount} landmark embeddings, got {landmarkEmbeddings.Count}.", nameof(landmarkEmbeddings));
        }

        var srcDim = landmarkEmbeddings[0]?.Length ?? 0;
        if (srcDim <= 0) { throw new ArgumentException("Landmark embedding dimension must be positive.", nameof(landmarkEmbeddings)); }

        var crossCov = AccumulateCrossCovariance(landmarkEmbeddings, srcDim);
        var rotation = JacobiSvdSolver.SolveOrthogonalProcrustes(crossCov, srcDim, CanonicalDimensions);
        _calibrated[encoderId] = (srcDim, rotation);
    }

    public bool IsCalibrated(string encoderId)
        => !string.IsNullOrWhiteSpace(encoderId) && _calibrated.ContainsKey(encoderId);

    public float[] Project(string encoderId, ReadOnlySpan<float> embedding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encoderId);
        if (!_calibrated.TryGetValue(encoderId, out var cal))
        {
            throw new InvalidOperationException($"Encoder '{encoderId}' is not calibrated.");
        }
        if (embedding.Length != cal.SourceDim)
        {
            throw new ArgumentException($"Encoder '{encoderId}' expects dimension {cal.SourceDim}, got {embedding.Length}.", nameof(embedding));
        }

        var srcNorm = embedding.ToArray();
        VectorMath.NormalizeInPlace(srcNorm);
        var output = new float[CanonicalDimensions];
        for (var i = 0; i < srcNorm.Length; i++)
        {
            var xi = srcNorm[i];
            if (MathF.Abs(xi) <= 1e-9f) { continue; }
            var rowOff = i * CanonicalDimensions;
            for (var j = 0; j < CanonicalDimensions; j++) { output[j] += xi * cal.Matrix[rowOff + j]; }
        }
        VectorMath.NormalizeInPlace(output);
        return output;
    }

    private static float[] AccumulateCrossCovariance(IReadOnlyList<float[]> landmarkEmbeddings, int srcDim)
    {
        var refBasis = ProcrustesLandmarks.ReferenceBasis384;
        var crossCov = new double[srcDim * CanonicalDimensions];
        for (var k = 0; k < ProcrustesLandmarks.LandmarkCount; k++)
        {
            var raw = landmarkEmbeddings[k];
            if (raw is null || raw.Length != srcDim)
            {
                throw new ArgumentException("All landmark embeddings must share the same dimension.", nameof(landmarkEmbeddings));
            }
            var x = (float[])raw.Clone();
            VectorMath.NormalizeInPlace(x);
            var refOff = k * CanonicalDimensions;
            for (var i = 0; i < srcDim; i++)
            {
                var xi = (double)x[i];
                for (var j = 0; j < CanonicalDimensions; j++) { crossCov[(i * CanonicalDimensions) + j] += xi * refBasis[refOff + j]; }
            }
        }
        var result = new float[crossCov.Length];
        for (var i = 0; i < crossCov.Length; i++) { result[i] = (float)crossCov[i]; }
        return result;
    }
}
