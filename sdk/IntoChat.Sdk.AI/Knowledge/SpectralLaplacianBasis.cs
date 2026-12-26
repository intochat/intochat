namespace IntoChat.Sdk.AI.Knowledge;

public sealed record SpectralDecomposition(
    float[] NormalizedEigenvalues,
    float FiedlerAlgebraicConnectivity,
    float[] FiedlerForegroundPartition,
    float LowFrequencyBackgroundEnergy,
    float HighFrequencyBoundaryEnergy,
    float[] CanonicalSpectralEmbedding);

public static class SpectralLaplacianBasis
{
    public const int CanonicalDimensions = 384;

    public static SpectralDecomposition ComputeGraphSpectrum(
        double[] adjacencyMatrix, int vertexCount, int targetEmbeddingDim = CanonicalDimensions)
    {
        ArgumentNullException.ThrowIfNull(adjacencyMatrix);
        if (vertexCount <= 0 || adjacencyMatrix.Length != vertexCount * vertexCount)
        {
            throw new ArgumentException("Adjacency matrix length must equal vertexCount^2.");
        }
        var normLaplacian = BuildNormalizedLaplacian(adjacencyMatrix, vertexCount);
        var (eigRaw, eigVecs) = SymmetricJacobiEigen(normLaplacian, vertexCount, maxSweeps: 22);
        var order = Enumerable.Range(0, vertexCount).OrderBy(idx => eigRaw[idx]).ToArray();
        var sortedEigenvalues = new float[vertexCount];
        for (var k = 0; k < vertexCount; k++) { sortedEigenvalues[k] = (float)Math.Max(0.0, eigRaw[order[k]]); }
        var (lowFreq, highFreq) = ComputeBandEnergies(sortedEigenvalues);
        var canonical = BuildCanonicalDescriptor(sortedEigenvalues, vertexCount, targetEmbeddingDim);
        var fiedler = vertexCount >= 2 ? sortedEigenvalues[1] : 0f;
        var fiedlerVec = ExtractFiedlerVector(eigVecs, order, vertexCount);
        return new SpectralDecomposition(sortedEigenvalues, fiedler, fiedlerVec, lowFreq, highFreq, canonical);
    }

    private static double[] BuildNormalizedLaplacian(double[] adjacencyMatrix, int vertexCount)
    {
        var invSqrtDeg = new double[vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            var deg = 0.0;
            for (var j = 0; j < vertexCount; j++) { deg += Math.Max(0.0, adjacencyMatrix[(i * vertexCount) + j]); }
            invSqrtDeg[i] = deg > 1e-12 ? 1.0 / Math.Sqrt(deg) : 0.0;
        }
        var norm = new double[vertexCount * vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            for (var j = 0; j < vertexCount; j++)
            {
                var aij = 0.5 * (Math.Max(0.0, adjacencyMatrix[(i * vertexCount) + j]) + Math.Max(0.0, adjacencyMatrix[(j * vertexCount) + i]));
                norm[(i * vertexCount) + j] = i == j
                    ? (invSqrtDeg[i] > 0.0 ? 1.0 - (aij * invSqrtDeg[i] * invSqrtDeg[i]) : 0.0)
                    : -aij * invSqrtDeg[i] * invSqrtDeg[j];
            }
        }
        return norm;
    }

    private static (float Low, float High) ComputeBandEnergies(float[] sortedEigenvalues)
    {
        float low = 0f, high = 0f;
        foreach (var lam in sortedEigenvalues)
        {
            if (lam < 0.25f) { low += 1f - lam; }
            else if (lam >= 1.20f) { high += lam; }
        }
        return (low, high);
    }

    private static float[] BuildCanonicalDescriptor(float[] sortedEigenvalues, int vertexCount, int targetEmbeddingDim)
    {
        var descriptor = new float[Math.Max(32, Math.Min(128, targetEmbeddingDim))];
        var copyCount = Math.Min(sortedEigenvalues.Length, descriptor.Length / 2);
        for (var i = 0; i < copyCount; i++) { descriptor[i] = sortedEigenvalues[i]; }
        for (var h = 0; h < descriptor.Length - copyCount; h++)
        {
            var t = 0.15 * (h + 1);
            var trace = 0.0;
            for (var k = 0; k < sortedEigenvalues.Length; k++) { trace += Math.Exp(-t * sortedEigenvalues[k]); }
            descriptor[copyCount + h] = (float)(trace / vertexCount);
        }
        var output = new float[targetEmbeddingDim];
        for (var i = 0; i < descriptor.Length; i++) { output[i % targetEmbeddingDim] += descriptor[i]; }
        NormalizeInPlace(output);
        return output;
    }

    private static void NormalizeInPlace(float[] vector)
    {
        var sumSq = 0.0;
        for (var i = 0; i < vector.Length; i++) { sumSq += vector[i] * vector[i]; }
        if (sumSq <= 1e-12) { return; }
        var invNorm = (float)(1.0 / Math.Sqrt(sumSq));
        for (var i = 0; i < vector.Length; i++) { vector[i] *= invNorm; }
    }

    private static float[] ExtractFiedlerVector(double[] eigVecs, int[] order, int vertexCount)
    {
        var fiedlerVec = new float[vertexCount];
        if (vertexCount < 2) { return fiedlerVec; }
        var col = order[1];
        for (var i = 0; i < vertexCount; i++) { fiedlerVec[i] = (float)eigVecs[(i * vertexCount) + col]; }
        return fiedlerVec;
    }

    public static SpectralDecomposition Decompose2DSignalGrid(
        ReadOnlySpan<float> gridIntensities, int gridWidth, int gridHeight, float sigma = 0.25f,
        int targetEmbeddingDim = CanonicalDimensions)
    {
        if (gridWidth <= 0 || gridHeight <= 0 || gridIntensities.Length < gridWidth * gridHeight)
        {
            throw new ArgumentException("Grid intensities must contain at least gridWidth * gridHeight samples.");
        }
        var n = gridWidth * gridHeight;
        var adj = new double[n * n];
        var twoSigmaSq = 2.0 * Math.Max(0.01, sigma * sigma);
        var tv = 0.0;
        var edges = 0;
        for (var y = 0; y < gridHeight; y++)
        {
            for (var x = 0; x < gridWidth; x++)
            {
                var u = (y * gridWidth) + x;
                if (x + 1 < gridWidth) { AddGridEdge(adj, n, u, u + 1, gridIntensities[u] - gridIntensities[u + 1], twoSigmaSq, ref tv, ref edges); }
                if (y + 1 < gridHeight) { AddGridEdge(adj, n, u, u + gridWidth, gridIntensities[u] - gridIntensities[u + gridWidth], twoSigmaSq, ref tv, ref edges); }
            }
        }
        var baseSpec = ComputeGraphSpectrum(adj, n, targetEmbeddingDim);
        var dirichlet = edges > 0 ? (float)(tv / edges) * n : baseSpec.HighFrequencyBoundaryEnergy;
        return baseSpec with { HighFrequencyBoundaryEnergy = dirichlet };
    }

    private static void AddGridEdge(double[] adj, int n, int u, int v, float diff, double twoSigmaSq, ref double tv, ref int edges)
    {
        tv += diff * diff;
        edges++;
        var w = Math.Exp(-(diff * diff) / twoSigmaSq);
        adj[(u * n) + v] = adj[(v * n) + u] = w;
    }

    public static SpectralDecomposition DecomposeStructuralTree(
        string structuredText, int maxNodes = 32, int targetEmbeddingDim = CanonicalDimensions)
    {
        if (string.IsNullOrWhiteSpace(structuredText)) { return ComputeGraphSpectrum([0.0], 1, targetEmbeddingDim); }
        var cap = Math.Clamp(maxNodes, 4, 48);
        var parents = new List<int>(cap) { -1 };
        var stack = new Stack<int>();
        stack.Push(0);
        foreach (var ch in structuredText)
        {
            if (parents.Count >= cap) { break; }
            if (ch is '{' or '[' or '(') { parents.Add(stack.Peek()); stack.Push(parents.Count - 1); }
            else if (ch is '}' or ']' or ')' && stack.Count > 1) { _ = stack.Pop(); }
            else if (ch is ';' or ',' or ':') { parents.Add(stack.Peek()); }
        }
        while (parents.Count < 4) { parents.Add(0); }
        var adj = new double[parents.Count * parents.Count];
        for (var i = 1; i < parents.Count; i++)
        {
            if (parents[i] >= 0 && parents[i] < parents.Count) { adj[(parents[i] * parents.Count) + i] = adj[(i * parents.Count) + parents[i]] = 1.0; }
        }
        return ComputeGraphSpectrum(adj, parents.Count, targetEmbeddingDim);
    }

    private static (double[] Eigenvalues, double[] Eigenvectors) SymmetricJacobiEigen(double[] a, int n, int maxSweeps)
    {
        var work = (double[])a.Clone();
        var v = new double[n * n];
        for (var i = 0; i < n; i++) { v[(i * n) + i] = 1.0; }
        for (var sweep = 0; sweep < maxSweeps; sweep++)
        {
            if (RunJacobiSweep(work, v, n) <= 1e-10) { break; }
        }
        var eig = new double[n];
        for (var i = 0; i < n; i++) { eig[i] = work[(i * n) + i]; }
        return (eig, v);
    }

    private static double RunJacobiSweep(double[] work, double[] v, int n)
    {
        var maxOff = 0.0;
        for (var p = 0; p < n - 1; p++)
        {
            for (var q = p + 1; q < n; q++)
            {
                var apq = work[(p * n) + q];
                var abs = Math.Abs(apq);
                if (abs > maxOff) { maxOff = abs; }
                if (abs > 1e-11) { RotateJacobiPair(work, v, n, p, q, apq); }
            }
        }
        return maxOff;
    }

    private static void RotateJacobiPair(double[] work, double[] v, int n, int p, int q, double apq)
    {
        double app = work[(p * n) + p], aqq = work[(q * n) + q], tau = (aqq - app) / (2.0 * apq);
        var t = tau >= 0.0 ? 1.0 / (tau + Math.Sqrt(1.0 + (tau * tau))) : -1.0 / (-tau + Math.Sqrt(1.0 + (tau * tau)));
        double c = 1.0 / Math.Sqrt(1.0 + (t * t)), s = t * c;
        work[(p * n) + p] = app - (t * apq);
        work[(q * n) + q] = aqq + (t * apq);
        work[(p * n) + q] = work[(q * n) + p] = 0.0;
        for (var r = 0; r < n; r++)
        {
            if (r != p && r != q)
            {
                double arp = work[(r * n) + p], arq = work[(r * n) + q];
                work[(r * n) + p] = work[(p * n) + r] = (c * arp) - (s * arq);
                work[(r * n) + q] = work[(q * n) + r] = (s * arp) + (c * arq);
            }
            double vrp = v[(r * n) + p], vrq = v[(r * n) + q];
            v[(r * n) + p] = (c * vrp) - (s * vrq);
            v[(r * n) + q] = (s * vrp) + (c * vrq);
        }
    }
}
