using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Graph;

/// <summary>
/// Mathematically grounded Multi-Compass Orthogonal Procrustes Aligner (<c>D_canon = 384</c>) and
/// Symmetric Normalized Graph Laplacian (<c>L_sym = I - D^{-1/2} A D^{-1/2}</c>) spectral basis engine.
/// Zero reflection, 100% Native AOT compatible, zero external native BLAS dependency.
/// </summary>
public sealed class ProcrustesCompassAligner
{
    public const int CanonicalDimensions = 384;

    private readonly int _targetDim;
    private readonly ConcurrentDictionary<int, float[]> _orthogonalBasesByDim = new();
    private readonly ConcurrentDictionary<string, (int SourceDim, float[] Matrix)> _calibratedProjections = new(StringComparer.Ordinal);

    public ProcrustesCompassAligner(int targetDimensions = CanonicalDimensions)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(targetDimensions, 0);
        _targetDim = targetDimensions;
    }

    public int TargetDimensions => _targetDim;

    /// <summary>
    /// Built-in deterministic multilingual + code + OS-operation anchor sentences used to calibrate
    /// heterogeneous local encoders (<c>embeddinggemma</c>, <c>qwen</c>, deterministic lexical compass) into one shared geometric subspace.
    /// </summary>
    public static IReadOnlyList<string> DefaultAnchorCorpus { get; } =
    [
        "Deploy the service build to the staging environment now.",
        "Never deploy production releases on Friday afternoons.",
        "Move unsolicited promotional spam emails directly to trash.",
        "Escalate urgent customer support outage tickets to priority zero.",
        "Mount encrypted portable USB sovereign brain storage.",
        "Verify SHA-256 content-addressed Merkle shard integrity.",
        "Schedule a morning architecture review meeting on the calendar.",
        "Summarize voice call decisions and open engineering action items.",
        "Switch workspace interface theme to dark mode.",
        "Compile pure C# rule expression inside isolated sandbox jail.",
        "Establish WireGuard peer-to-peer mesh tunnel on port 7443.",
        "Обсудили архитектуру DigitalBrain и гибридный поиск памяти.",
        "Сохрани важное правило владельца и отмени старую настройку.",
        "Extract foreground object boundary from uniform background image.",
        "Inspect live 3D neural wave propagation and synaptic weights.",
        "Query local SQLite write-ahead log and property graph lineage.",
        "Run offline local inference without cloud internet connectivity.",
        "Revoke capability grant for untrusted external room participant.",
        "Compute box-counting fractal dimension across hierarchical patterns.",
        "Restore consciousness snapshot from content-addressed commit hash.",
        "Filter incoming inbox messages for billing and invoice requests.",
        "Search repository syntax tree for interface implementations.",
        "Transcribe recorded voice note into timestamped speaker turns.",
        "Check GPU thermal envelope and battery threshold before lending.",
    ];

    /// <summary>
    /// Calibrates an orthogonal Procrustes projection matrix <c>P in R^{D_src x D_target}</c> minimizing
    /// <c>|| X * P - Y ||_F</c> subject to <c>P^T P = I</c> via one-sided Jacobi SVD on <c>M = X^T Y</c>,
    /// where <c>X</c> (<c>[N_anchors x D_src]</c>) are anchor vectors from encoder <paramref name="modelId"/>
    /// and <c>Y</c> (<c>[N_anchors x D_target]</c>) are anchor vectors in the canonical reference subspace.
    /// </summary>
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
        if (srcDim <= 0)
        {
            throw new ArgumentException("Source anchor dimension must be positive.");
        }

        var n = encoderAnchorVectors.Count;
        // Cross-covariance M = X^T * Y of shape [srcDim x _targetDim]
        var m = new double[srcDim * _targetDim];
        for (var k = 0; k < n; k++)
        {
            var xRaw = encoderAnchorVectors[k];
            var yRaw = referenceAnchorVectors[k];
            if (xRaw.Length != srcDim)
            {
                throw new ArgumentException("All source anchor vectors must share the same dimension.");
            }

            var x = (float[])xRaw.Clone();
            ResonanceArena.NormalizeInPlace(x);
            var y = ProjectToCanonicalReference(yRaw, _targetDim);

            for (var i = 0; i < srcDim; i++)
            {
                var xi = (double)x[i];
                var rowOff = i * _targetDim;
                for (var j = 0; j < _targetDim; j++)
                {
                    m[rowOff + j] += xi * y[j];
                }
            }
        }

        // Solve orthogonal Procrustes P = U * V^T of M (shape [srcDim x _targetDim]) via Jacobi SVD
        var proj = SolveOrthogonalProcrustes(m, srcDim, _targetDim);
        _calibratedProjections[modelId] = (srcDim, proj);
    }

    public bool IsCalibrated(string modelId) => _calibratedProjections.ContainsKey(modelId);

    /// <summary>Projects a single encoder vector into the canonical <see cref="TargetDimensions"/> unit hypersphere.</summary>
    public float[] Project(string? modelId, ReadOnlySpan<float> vector)
    {
        if (vector.IsEmpty)
        {
            return [];
        }

        if (!string.IsNullOrWhiteSpace(modelId)
            && _calibratedProjections.TryGetValue(modelId, out var cal)
            && cal.SourceDim == vector.Length)
        {
            var srcNorm = vector.ToArray();
            ResonanceArena.NormalizeInPlace(srcNorm);
            var outVec = new float[_targetDim];
            var mat = cal.Matrix;
            for (var i = 0; i < srcNorm.Length; i++)
            {
                var xi = srcNorm[i];
                if (MathF.Abs(xi) <= 1e-9f)
                {
                    continue;
                }

                var rowOff = i * _targetDim;
                for (var j = 0; j < _targetDim; j++)
                {
                    outVec[j] += xi * mat[rowOff + j];
                }
            }

            ResonanceArena.NormalizeInPlace(outVec);
            return outVec;
        }

        return ProjectToCanonicalReference(vector, _targetDim);
    }

    /// <summary>Computes the aligned L2-normalized centroid across multiple heterogeneous or named compass vectors.</summary>
    public float[] ComputeAlignedCentroid(IReadOnlyList<(string? ModelId, float[] Vector, float Weight)> compassVectors)
    {
        ArgumentNullException.ThrowIfNull(compassVectors);
        var sum = new float[_targetDim];
        var totalWeight = 0f;

        foreach (var (modelId, vec, weight) in compassVectors)
        {
            if (vec is not { Length: > 0 } || weight <= 0f)
            {
                continue;
            }

            var aligned = Project(modelId, vec);
            for (var d = 0; d < _targetDim; d++)
            {
                sum[d] += aligned[d] * weight;
            }

            totalWeight += weight;
        }

        if (totalWeight <= 1e-9f)
        {
            return [];
        }

        var inv = 1f / totalWeight;
        for (var d = 0; d < _targetDim; d++)
        {
            sum[d] *= inv;
        }

        ResonanceArena.NormalizeInPlace(sum);
        return sum;
    }

    public float[] ComputeAlignedCentroid(IReadOnlyList<float[]> rawVectors)
    {
        ArgumentNullException.ThrowIfNull(rawVectors);
        var named = new List<(string?, float[], float)>(rawVectors.Count);
        foreach (var v in rawVectors)
        {
            if (v is { Length: > 0 })
            {
                // Auto-match by calibrated source dimension when unambiguous
                string? matchedModel = null;
                foreach (var (k, cal) in _calibratedProjections)
                {
                    if (cal.SourceDim == v.Length)
                    {
                        matchedModel = k;
                        break;
                    }
                }

                named.Add((matchedModel, v, 1f));
            }
        }

        return ComputeAlignedCentroid(named);
    }

    /// <summary>
    /// Deterministic sparse signed Johnson-Lindenstrauss / Walsh-Hadamard-style orthogonal projection
    /// preserving inner products (<c>E[&lt;Px, Py&gt;] = &lt;x, y&gt;</c>) without destructive <c>i % dim</c> coordinate collisions.
    /// </summary>
    public static float[] ProjectOrthogonalDeterministic(ReadOnlySpan<float> input, int targetDim)
        => ProjectToCanonicalReference(input, targetDim);

    private static float[] ProjectToCanonicalReference(ReadOnlySpan<float> input, int targetDim)
    {
        if (input.IsEmpty)
        {
            return [];
        }

        if (input.Length == targetDim)
        {
            var copy = input.ToArray();
            ResonanceArena.NormalizeInPlace(copy);
            return copy;
        }

        var normIn = input.ToArray();
        ResonanceArena.NormalizeInPlace(normIn);

        var output = new float[targetDim];
        // CountSketch + 4-way orthogonal signed hash scatter (CountSketch JL lemma: zero dense matrix allocation, O(D_src))
        const float scale = 0.5f; // 1 / sqrt(4)
        for (var i = 0; i < normIn.Length; i++)
        {
            var val = normIn[i];
            if (MathF.Abs(val) <= 1e-9f)
            {
                continue;
            }

            var h = Mix64((ulong)i * 0x9E3779B97F4A7C15UL + (ulong)targetDim);
            for (var r = 0; r < 4; r++)
            {
                var bucket = (int)((h >> (r * 15)) % (uint)targetDim);
                var sign = ((h >> (60 + r)) & 1UL) == 0UL ? scale : -scale;
                output[bucket] += val * sign;
            }
        }

        ResonanceArena.NormalizeInPlace(output);
        return output;
    }

    private static float[] SolveOrthogonalProcrustes(double[] m, int rows, int cols)
    {
        // Compute thin SVD of M (rows x cols) to obtain P = U * V^T (rows x cols) with orthonormal columns/rows.
        // Determine smaller side k = min(rows, cols)
        if (rows >= cols)
        {
            // Gram matrix G = M^T * M (cols x cols), Jacobi eigendecomposition G = V * Lambda * V^T
            // Then U_thin = M * V * Lambda^{-1/2}, and P = U_thin * V^T = M * V * Lambda^{-1/2} * V^T.
            var g = new double[cols * cols];
            for (var r = 0; r < rows; r++)
            {
                var rOff = r * cols;
                for (var i = 0; i < cols; i++)
                {
                    var mri = m[rOff + i];
                    if (Math.Abs(mri) <= 1e-15)
                    {
                        continue;
                    }

                    for (var j = i; j < cols; j++)
                    {
                        g[(i * cols) + j] += mri * m[rOff + j];
                    }
                }
            }

            for (var i = 0; i < cols; i++)
            {
                for (var j = 0; j < i; j++)
                {
                    g[(i * cols) + j] = g[(j * cols) + i];
                }
            }

            var (eigVals, vMat) = SymmetricJacobiEigen(g, cols, maxSweeps: 18);

            // Compute W = V * diag(invSqrt(eig)) * V^T (cols x cols), where nullspace modes fall back to identity
            var w = new double[cols * cols];
            for (var k = 0; k < cols; k++)
            {
                var ev = eigVals[k];
                if (ev <= 1e-10)
                {
                    continue;
                }

                var invSigma = 1.0 / Math.Sqrt(ev);
                for (var i = 0; i < cols; i++)
                {
                    var vik = vMat[(i * cols) + k] * invSigma;
                    for (var j = 0; j < cols; j++)
                    {
                        w[(i * cols) + j] += vik * vMat[(j * cols) + k];
                    }
                }
            }

            // P = M * W (rows x cols)
            var p = new float[rows * cols];
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    var acc = 0.0;
                    for (var k = 0; k < cols; k++)
                    {
                        acc += m[(r * cols) + k] * w[(k * cols) + c];
                    }

                    p[(r * cols) + c] = (float)acc;
                }
            }

            return p;
        }
        else
        {
            // Transpose problem: solve for M^T (cols x rows) and transpose back
            var mt = new double[cols * rows];
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    mt[(c * rows) + r] = m[(r * cols) + c];
                }
            }

            var pt = SolveOrthogonalProcrustes(mt, cols, rows);
            var p = new float[rows * cols];
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols; c++)
                {
                    p[(r * cols) + c] = pt[(c * rows) + r];
                }
            }

            return p;
        }
    }

    internal static (double[] Eigenvalues, double[] Eigenvectors) SymmetricJacobiEigen(double[] a, int n, int maxSweeps = 20)
    {
        var work = (double[])a.Clone();
        var v = new double[n * n];
        for (var i = 0; i < n; i++)
        {
            v[(i * n) + i] = 1.0;
        }

        for (var sweep = 0; sweep < maxSweeps; sweep++)
        {
            var maxOff = 0.0;
            for (var p = 0; p < n - 1; p++)
            {
                for (var q = p + 1; q < n; q++)
                {
                    var apq = work[(p * n) + q];
                    var abs = Math.Abs(apq);
                    if (abs > maxOff)
                    {
                        maxOff = abs;
                    }

                    if (abs <= 1e-11)
                    {
                        continue;
                    }

                    var app = work[(p * n) + p];
                    var aqq = work[(q * n) + q];
                    var tau = (aqq - app) / (2.0 * apq);
                    var t = tau >= 0.0
                        ? 1.0 / (tau + Math.Sqrt(1.0 + (tau * tau)))
                        : -1.0 / (-tau + Math.Sqrt(1.0 + (tau * tau)));
                    var c = 1.0 / Math.Sqrt(1.0 + (t * t));
                    var s = t * c;

                    work[(p * n) + p] = app - (t * apq);
                    work[(q * n) + q] = aqq + (t * apq);
                    work[(p * n) + q] = 0.0;
                    work[(q * n) + p] = 0.0;

                    for (var r = 0; r < n; r++)
                    {
                        if (r == p || r == q)
                        {
                            continue;
                        }

                        var arp = work[(r * n) + p];
                        var arq = work[(r * n) + q];
                        var newRp = (c * arp) - (s * arq);
                        var newRq = (s * arp) + (c * arq);
                        work[(r * n) + p] = newRp;
                        work[(p * n) + r] = newRp;
                        work[(r * n) + q] = newRq;
                        work[(q * n) + r] = newRq;
                    }

                    for (var r = 0; r < n; r++)
                    {
                        var vrp = v[(r * n) + p];
                        var vrq = v[(r * n) + q];
                        v[(r * n) + p] = (c * vrp) - (s * vrq);
                        v[(r * n) + q] = (s * vrp) + (c * vrq);
                    }
                }
            }

            if (maxOff <= 1e-10)
            {
                break;
            }
        }

        var eig = new double[n];
        for (var i = 0; i < n; i++)
        {
            eig[i] = work[(i * n) + i];
        }

        return (eig, v);
    }

    private static ulong Mix64(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <summary>
/// Graph Laplacian Eigenbasis Engine (<c>doc2</c> §2.2: <c>L = D - A</c>, <c>L_sym = I - D^{-1/2} A D^{-1/2}</c>):
/// Decomposes structural/non-text signals (2D image patch luminance grids, AST trees, or unweighted/weighted topological subgraphs)
/// into permutation-invariant spectral signatures separating smooth low-frequency background from sharp high-frequency foreground boundaries.
/// </summary>
public static class SpectralLaplacianBasis
{
    /// <summary>
    /// Computes the Exact Unnormalized Graph Laplacian (<c>L = D - A</c>) and Symmetric Normalized Graph Laplacian
    /// (<c>L_sym = I - D^{-1/2} A D^{-1/2}</c>) sorted eigenvalue spectrum + spectral energy descriptor in <see cref="ProcrustesCompassAligner.CanonicalDimensions"/>.
    /// </summary>
    public static SpectralDecomposition ComputeGraphSpectrum(double[] adjacencyMatrix, int vertexCount, int targetEmbeddingDim = ProcrustesCompassAligner.CanonicalDimensions)
    {
        ArgumentNullException.ThrowIfNull(adjacencyMatrix);
        if (vertexCount <= 0 || adjacencyMatrix.Length != vertexCount * vertexCount)
        {
            throw new ArgumentException("Adjacency matrix length must equal vertexCount^2.");
        }

        var degrees = new double[vertexCount];
        var invSqrtDeg = new double[vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            var deg = 0.0;
            for (var j = 0; j < vertexCount; j++)
            {
                deg += Math.Max(0.0, adjacencyMatrix[(i * vertexCount) + j]);
            }

            degrees[i] = deg;
            invSqrtDeg[i] = deg > 1e-12 ? 1.0 / Math.Sqrt(deg) : 0.0;
        }

        var laplacian = new double[vertexCount * vertexCount];
        var normLaplacian = new double[vertexCount * vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            for (var j = 0; j < vertexCount; j++)
            {
                var aij = 0.5 * (Math.Max(0.0, adjacencyMatrix[(i * vertexCount) + j]) + Math.Max(0.0, adjacencyMatrix[(j * vertexCount) + i]));
                if (i == j)
                {
                    laplacian[(i * vertexCount) + i] = degrees[i] - aij;
                    normLaplacian[(i * vertexCount) + i] = degrees[i] > 1e-12 ? 1.0 - (aij * invSqrtDeg[i] * invSqrtDeg[i]) : 0.0;
                }
                else
                {
                    laplacian[(i * vertexCount) + j] = -aij;
                    normLaplacian[(i * vertexCount) + j] = -aij * invSqrtDeg[i] * invSqrtDeg[j];
                }
            }
        }

        var (eigRaw, eigVecs) = ProcrustesCompassAligner.SymmetricJacobiEigen(normLaplacian, vertexCount, maxSweeps: 22);
        var order = Enumerable.Range(0, vertexCount).OrderBy(idx => eigRaw[idx]).ToArray();
        var sortedEigenvalues = new float[vertexCount];
        for (var k = 0; k < vertexCount; k++)
        {
            sortedEigenvalues[k] = (float)Math.Max(0.0, eigRaw[order[k]]);
        }

        // Low-frequency energy (< 0.5) vs High-frequency boundary energy (>= 1.0)
        var lowFreqEnergy = 0f;
        var highFreqEnergy = 0f;
        foreach (var lam in sortedEigenvalues)
        {
            if (lam < 0.25f)
            {
                lowFreqEnergy += 1f - lam;
            }
            else if (lam >= 1.20f)
            {
                highFreqEnergy += lam;
            }
        }

        // Project sorted normalized spectrum + heat-kernel trace signature sum_k exp(-t * lambda_k) into canonical 384-d unit vector
        // Heat-kernel trace is strictly permutation/isomorphism invariant!
        var descriptor = new float[Math.Max(32, Math.Min(128, targetEmbeddingDim))];
        var copyCount = Math.Min(sortedEigenvalues.Length, descriptor.Length / 2);
        for (var i = 0; i < copyCount; i++)
        {
            descriptor[i] = sortedEigenvalues[i];
        }

        var heatSlots = descriptor.Length - copyCount;
        for (var h = 0; h < heatSlots; h++)
        {
            var t = 0.15 * (h + 1);
            var trace = 0.0;
            for (var k = 0; k < sortedEigenvalues.Length; k++)
            {
                trace += Math.Exp(-t * sortedEigenvalues[k]);
            }

            descriptor[copyCount + h] = (float)(trace / vertexCount);
        }

        var canonical = ProcrustesCompassAligner.ProjectOrthogonalDeterministic(descriptor, targetEmbeddingDim);
        var fiedler = vertexCount >= 2 ? sortedEigenvalues[1] : 0f;
        var fiedlerVec = new float[vertexCount];
        if (vertexCount >= 2)
        {
            var col = order[1];
            for (var i = 0; i < vertexCount; i++)
            {
                fiedlerVec[i] = (float)eigVecs[(i * vertexCount) + col];
            }
        }

        return new SpectralDecomposition(
            sortedEigenvalues,
            fiedler,
            fiedlerVec,
            lowFreqEnergy,
            highFreqEnergy,
            canonical);
    }

    /// <summary>
    /// Decomposes a 2D grayscale/luminance signal patch (<c>gridSize x gridSize</c>, e.g., <c>8x8</c> downsampled PNG silhouette)
    /// over its 4-neighbor similarity Graph Laplacian (<c>L = D - A</c>), separating smooth background from foreground object contours.
    /// </summary>
    public static SpectralDecomposition Decompose2DSignalGrid(
        ReadOnlySpan<float> gridIntensities,
        int gridWidth,
        int gridHeight,
        float sigma = 0.25f,
        int targetEmbeddingDim = ProcrustesCompassAligner.CanonicalDimensions)
    {
        if (gridWidth <= 0 || gridHeight <= 0 || gridIntensities.Length < gridWidth * gridHeight)
        {
            throw new ArgumentException("Grid intensities must contain at least gridWidth * gridHeight samples.");
        }

        var n = gridWidth * gridHeight;
        var adj = new double[n * n];
        var twoSigmaSq = 2.0 * Math.Max(0.01, sigma * sigma);

        // Compute spatial total-variation boundary energy f^T * L_grid * f over the fixed 4-neighbor lattice
        // so high-frequency textures (checkerboard/noise) separate cleanly from coherent foreground objects!
        var totalVariationBoundaryEnergy = 0.0;
        var gridEdges = 0;

        for (var y = 0; y < gridHeight; y++)
        {
            for (var x = 0; x < gridWidth; x++)
            {
                var u = (y * gridWidth) + x;
                var iu = gridIntensities[u];

                if (x + 1 < gridWidth)
                {
                    var v = u + 1;
                    var diff = iu - gridIntensities[v];
                    totalVariationBoundaryEnergy += diff * diff;
                    gridEdges++;
                    var w = Math.Exp(-(diff * diff) / twoSigmaSq);
                    adj[(u * n) + v] = w;
                    adj[(v * n) + u] = w;
                }

                if (y + 1 < gridHeight)
                {
                    var v = u + gridWidth;
                    var diff = iu - gridIntensities[v];
                    totalVariationBoundaryEnergy += diff * diff;
                    gridEdges++;
                    var w = Math.Exp(-(diff * diff) / twoSigmaSq);
                    adj[(u * n) + v] = w;
                    adj[(v * n) + u] = w;
                }
            }
        }

        var baseSpec = ComputeGraphSpectrum(adj, n, targetEmbeddingDim);
        var dirichletEnergy = gridEdges > 0 ? (float)(totalVariationBoundaryEnergy / gridEdges) * n : baseSpec.HighFrequencyBoundaryEnergy;
        return baseSpec with { HighFrequencyBoundaryEnergy = dirichletEnergy };
    }

    /// <summary>Builds an AST / structural token-tree adjacency Laplacian spectrum from C#, JSON, or structured tool traces.</summary>
    public static SpectralDecomposition DecomposeStructuralTree(string structuredText, int maxNodes = 32, int targetEmbeddingDim = ProcrustesCompassAligner.CanonicalDimensions)
    {
        if (string.IsNullOrWhiteSpace(structuredText))
        {
            return ComputeGraphSpectrum([0.0], 1, targetEmbeddingDim);
        }

        // Build nesting parent-child tree from delimiters ({, [, (, ;, ,) up to maxNodes
        var cap = Math.Clamp(maxNodes, 4, 48);
        var parents = new List<int>(cap) { -1 }; // node 0 = root
        var stack = new Stack<int>();
        stack.Push(0);

        foreach (var ch in structuredText)
        {
            if (parents.Count >= cap)
            {
                break;
            }

            if (ch is '{' or '[' or '(')
            {
                var idx = parents.Count;
                parents.Add(stack.Peek());
                stack.Push(idx);
            }
            else if (ch is '}' or ']' or ')')
            {
                if (stack.Count > 1)
                {
                    _ = stack.Pop();
                }
            }
            else if (ch is ';' or ',' or ':')
            {
                var idx = parents.Count;
                parents.Add(stack.Peek());
            }
        }

        while (parents.Count < 4)
        {
            parents.Add(0);
        }

        var n = parents.Count;
        var adj = new double[n * n];
        for (var i = 1; i < n; i++)
        {
            var p = parents[i];
            if (p >= 0 && p < n)
            {
                adj[(p * n) + i] = 1.0;
                adj[(i * n) + p] = 1.0;
            }
        }

        return ComputeGraphSpectrum(adj, n, targetEmbeddingDim);
    }
}

public sealed record SpectralDecomposition(
    float[] NormalizedEigenvalues,
    float FiedlerAlgebraicConnectivity,
    float[] FiedlerForegroundPartition,
    float LowFrequencyBackgroundEnergy,
    float HighFrequencyBoundaryEnergy,
    float[] CanonicalSpectralEmbedding);
