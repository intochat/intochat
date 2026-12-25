using System.Numerics.Tensors;

namespace IntoChat.Knowledge.Engine;

/// <summary>
/// Pure AOT-safe orthogonal Procrustes aligner mapping 384-D embedder spaces
/// onto the canonical reference landmark gauge Y_ref^(v1).
/// </summary>
public static class ProcrustesAligner
{
    public const int CanonicalDim = 384;
    public const int LandmarkCount = 128;
    private const int MaxExactDim = 32;
    private const int BlockDim = 8;

    private static readonly float[] ReferenceLandmarksData = BuildReferenceLandmarks();

    public static ReadOnlyMemory<float> ReferenceLandmarks => ReferenceLandmarksData;

    public static float[] FitOrthogonalMatrix(
        ReadOnlySpan<float> sourceLandmarks, ReadOnlySpan<float> targetLandmarks, int count, int dim)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(count, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(dim, 0);
        if (sourceLandmarks.Length < count * dim || targetLandmarks.Length < count * dim) { throw new ArgumentException("Landmark buffers are smaller than count * dim."); }
        var q = new float[dim * dim];
        if (dim <= MaxExactDim) { FitBlock(sourceLandmarks, targetLandmarks, count, dim, 0, dim, q); return q; }
        for (var offset = 0; offset < dim; offset += BlockDim) { FitBlock(sourceLandmarks, targetLandmarks, count, dim, offset, Math.Min(BlockDim, dim - offset), q); }

        return q;
    }

    public static float[] Align(ReadOnlySpan<float> matrix, ReadOnlySpan<float> vector, int dim)
    {
        var result = new float[dim];
        for (var i = 0; i < dim; i++)
        {
            result[i] = TensorPrimitives.Dot(matrix.Slice(i * dim, dim), vector);
        }

        return result;
    }

    public static void AlignInPlace(ReadOnlySpan<float> matrix, Span<float> vector, int dim)
    {
        var scratch = dim <= 512 ? stackalloc float[dim] : new float[dim];
        vector[..dim].CopyTo(scratch);
        for (var i = 0; i < dim; i++)
        {
            vector[i] = TensorPrimitives.Dot(matrix.Slice(i * dim, dim), scratch);
        }
    }

    private static void FitBlock(
        ReadOnlySpan<float> src, ReadOnlySpan<float> dst, int count, int fullDim, int offset, int size, float[] qOut)
    {
        var m = ComputeCrossCovariance(src, dst, count, fullDim, offset, size);
        var s = ComputeGram(m, size);
        var v = JacobiEigenvectors(s, size, out var eigenvalues);
        var qBlock = ComputePolarFactor(m, v, eigenvalues, size);
        for (var r = 0; r < size; r++)
        {
            var dstRow = (offset + r) * fullDim + offset;
            var srcRow = r * size;
            for (var c = 0; c < size; c++) { qOut[dstRow + c] = (float)qBlock[srcRow + c]; }
        }
    }

    private static double[] ComputeCrossCovariance(
        ReadOnlySpan<float> src, ReadOnlySpan<float> dst, int count, int fullDim, int offset, int size)
    {
        var m = new double[size * size];
        for (var k = 0; k < count; k++)
        {
            var baseIdx = k * fullDim + offset;
            for (var i = 0; i < size; i++)
            {
                double y = dst[baseIdx + i];
                var row = i * size;
                for (var j = 0; j < size; j++) { m[row + j] += y * src[baseIdx + j]; }
            }
        }

        return m;
    }

    private static double[] ComputeGram(double[] m, int n)
    {
        var s = new double[n * n];
        for (var i = 0; i < n; i++)
        {
            for (var j = i; j < n; j++)
            {
                var sum = 0.0;
                for (var k = 0; k < n; k++) { sum += m[k * n + i] * m[k * n + j]; }
                s[i * n + j] = sum;
                s[j * n + i] = sum;
            }
        }

        return s;
    }

    private static double[] JacobiEigenvectors(double[] a, int n, out double[] eigenvalues)
    {
        var v = new double[n * n];
        for (var i = 0; i < n; i++) { v[i * n + i] = 1.0; }

        for (var sweep = 0; sweep < 12; sweep++)
        {
            var maxOff = 0.0;
            for (var p = 0; p < n - 1; p++)
            {
                for (var q = p + 1; q < n; q++)
                {
                    var abs = Math.Abs(a[p * n + q]);
                    if (abs > maxOff) { maxOff = abs; }
                    if (abs > 1e-12) { ApplyJacobiRotation(a, v, n, p, q); }
                }
            }

            if (maxOff <= 1e-11) { break; }
        }

        eigenvalues = new double[n];
        for (var i = 0; i < n; i++) { eigenvalues[i] = a[i * n + i]; }
        return v;
    }

    private static void ApplyJacobiRotation(double[] a, double[] v, int n, int p, int q)
    {
        var app = a[p * n + p];
        var aqq = a[q * n + q];
        var apq = a[p * n + q];
        var tau = (aqq - app) / (2.0 * apq);
        var t = tau >= 0.0 ? 1.0 / (tau + Math.Sqrt(1.0 + tau * tau)) : -1.0 / (-tau + Math.Sqrt(1.0 + tau * tau));
        var c = 1.0 / Math.Sqrt(1.0 + t * t);
        var s = t * c;

        a[p * n + p] = app - t * apq;
        a[q * n + q] = aqq + t * apq;
        a[p * n + q] = a[q * n + p] = 0.0;

        for (var k = 0; k < n; k++)
        {
            if (k != p && k != q)
            {
                var akp = a[k * n + p];
                var akq = a[k * n + q];
                a[k * n + p] = a[p * n + k] = c * akp - s * akq;
                a[k * n + q] = a[q * n + k] = s * akp + c * akq;
            }

            var vkp = v[k * n + p];
            var vkq = v[k * n + q];
            v[k * n + p] = c * vkp - s * vkq;
            v[k * n + q] = s * vkp + c * vkq;
        }
    }

    private static double[] ComputePolarFactor(double[] m, double[] v, double[] eigenvalues, int n)
    {
        var invSqrt = new double[n];
        for (var i = 0; i < n; i++) { invSqrt[i] = 1.0 / Math.Sqrt(Math.Max(eigenvalues[i], 1e-12)); }

        var sInvSqrt = new double[n * n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                var sum = 0.0;
                for (var k = 0; k < n; k++) { sum += v[i * n + k] * invSqrt[k] * v[j * n + k]; }
                sInvSqrt[i * n + j] = sum;
            }
        }

        var q = new double[n * n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                var sum = 0.0;
                for (var k = 0; k < n; k++) { sum += m[i * n + k] * sInvSqrt[k * n + j]; }
                q[i * n + j] = sum;
            }
        }

        return q;
    }

    private static float[] BuildReferenceLandmarks()
    {
        var data = new float[LandmarkCount * CanonicalDim];
        ulong state = 0x517CC1B727220A95UL;
        for (var row = 0; row < LandmarkCount; row++)
        {
            var slice = data.AsSpan(row * CanonicalDim, CanonicalDim);
            for (var col = 0; col < CanonicalDim; col++)
            {
                state ^= state >> 12;
                state ^= state << 25;
                state ^= state >> 27;
                slice[col] = (((state * 0x2545F4914F6CDD1DUL) >> 40) / (float)(1 << 24)) * 2f - 1f;
            }

            var norm = TensorPrimitives.Norm(slice);
            if (norm > 1e-6f) { TensorPrimitives.Divide(slice, norm, slice); }
        }

        return data;
    }
}
