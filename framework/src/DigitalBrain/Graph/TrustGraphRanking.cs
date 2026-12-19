namespace DigitalBrain.Graph;

public readonly record struct TrustEdge(int SourceIndex, int TargetIndex, double Weight);

public sealed record EigenTrustOptions(
    double PreTrustWeight = 0.15,
    double DistrustPenalty = 1.0,
    double ConvergenceTolerance = 1e-6,
    int MaxIterations = 64);

public static class TrustGraphRanking
{
    public static double[] ComputeEigenTrust(
        int nodeCount,
        IReadOnlyList<TrustEdge> positiveEdges,
        IReadOnlyList<TrustEdge> negativeEdges,
        IReadOnlySet<int> revokedNodes,
        ReadOnlySpan<double> preTrust,
        EigenTrustOptions? options = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nodeCount);
        ArgumentNullException.ThrowIfNull(positiveEdges);
        ArgumentNullException.ThrowIfNull(negativeEdges);
        ArgumentNullException.ThrowIfNull(revokedNodes);

        if (nodeCount == 0)
        {
            return [];
        }

        var cfg = options ?? new EigenTrustOptions();
        var p = NormalizePreTrust(nodeCount, preTrust, revokedNodes);
        var cPlus = BuildRowNormalizedMatrix(nodeCount, positiveEdges, revokedNodes);
        var positiveTrust = RunPowerIteration(nodeCount, cPlus, p, cfg);

        var cMinus = BuildRowNormalizedMatrix(nodeCount, negativeEdges, revokedNodes);
        var distrust = MultiplyTranspose(nodeCount, cMinus, positiveTrust);
        return ApplyDistrustDamping(positiveTrust, distrust, revokedNodes, cfg.DistrustPenalty);
    }

    private static double[] NormalizePreTrust(
        int nodeCount,
        ReadOnlySpan<double> preTrust,
        IReadOnlySet<int> revokedNodes)
    {
        var result = new double[nodeCount];
        var sum = 0.0;
        var limit = Math.Min(nodeCount, preTrust.Length);
        for (var i = 0; i < limit; i++)
        {
            if (revokedNodes.Contains(i) || preTrust[i] <= 0.0)
            {
                continue;
            }

            result[i] = preTrust[i];
            sum += preTrust[i];
        }

        if (sum > 0.0)
        {
            ScaleInPlace(result, 1.0 / sum);
            return result;
        }

        return UniformActiveDistribution(nodeCount, revokedNodes);
    }

    private static double[] UniformActiveDistribution(int nodeCount, IReadOnlySet<int> revokedNodes)
    {
        var result = new double[nodeCount];
        var active = 0;
        for (var i = 0; i < nodeCount; i++)
        {
            if (!revokedNodes.Contains(i))
            {
                active++;
            }
        }

        if (active == 0)
        {
            return result;
        }

        var weight = 1.0 / active;
        for (var i = 0; i < nodeCount; i++)
        {
            if (!revokedNodes.Contains(i))
            {
                result[i] = weight;
            }
        }

        return result;
    }

    private static List<(int Target, double Weight)>[] BuildRowNormalizedMatrix(
        int nodeCount,
        IReadOnlyList<TrustEdge> edges,
        IReadOnlySet<int> revokedNodes)
    {
        var rows = new List<(int Target, double Weight)>[nodeCount];
        var rowSums = new double[nodeCount];

        foreach (var edge in edges)
        {
            if (!IsActiveEdge(edge, nodeCount, revokedNodes))
            {
                continue;
            }

            rows[edge.SourceIndex] ??= [];
            rows[edge.SourceIndex].Add((edge.TargetIndex, edge.Weight));
            rowSums[edge.SourceIndex] += edge.Weight;
        }

        NormalizeRows(rows, rowSums);
        return rows;
    }

    private static bool IsActiveEdge(TrustEdge edge, int nodeCount, IReadOnlySet<int> revokedNodes)
        => edge.SourceIndex >= 0
            && edge.SourceIndex < nodeCount
            && edge.TargetIndex >= 0
            && edge.TargetIndex < nodeCount
            && edge.Weight > 0.0
            && !revokedNodes.Contains(edge.SourceIndex)
            && !revokedNodes.Contains(edge.TargetIndex);

    private static void NormalizeRows(List<(int Target, double Weight)>[] rows, double[] rowSums)
    {
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (row is null || rowSums[i] <= 0.0)
            {
                continue;
            }

            var inv = 1.0 / rowSums[i];
            for (var j = 0; j < row.Count; j++)
            {
                row[j] = (row[j].Target, row[j].Weight * inv);
            }
        }
    }

    private static double[] RunPowerIteration(
        int nodeCount,
        List<(int Target, double Weight)>[] cPlus,
        double[] preTrust,
        EigenTrustOptions cfg)
    {
        var alpha = Math.Clamp(cfg.PreTrustWeight, 0.0, 1.0);
        var current = (double[])preTrust.Clone();

        for (var iter = 0; iter < cfg.MaxIterations; iter++)
        {
            var propagated = MultiplyTranspose(nodeCount, cPlus, current);
            var next = CombineAndMeasureDelta(propagated, preTrust, current, alpha, out var delta);
            current = next;
            if (delta <= cfg.ConvergenceTolerance)
            {
                break;
            }
        }

        return current;
    }

    private static double[] CombineAndMeasureDelta(
        double[] propagated,
        double[] preTrust,
        double[] current,
        double alpha,
        out double delta)
    {
        var next = new double[current.Length];
        var oneMinusAlpha = 1.0 - alpha;
        var sum = 0.0;
        for (var i = 0; i < next.Length; i++)
        {
            next[i] = (oneMinusAlpha * propagated[i]) + (alpha * preTrust[i]);
            sum += next[i];
        }

        if (sum > 0.0)
        {
            ScaleInPlace(next, 1.0 / sum);
        }

        delta = ComputeL1Delta(current, next);
        return next;
    }

    private static double[] MultiplyTranspose(
        int nodeCount,
        List<(int Target, double Weight)>[] matrix,
        double[] vector)
    {
        var result = new double[nodeCount];
        for (var src = 0; src < nodeCount; src++)
        {
            var row = matrix[src];
            var srcWeight = vector[src];
            if (row is null || srcWeight <= 0.0)
            {
                continue;
            }

            for (var j = 0; j < row.Count; j++)
            {
                result[row[j].Target] += srcWeight * row[j].Weight;
            }
        }

        return result;
    }

    private static double[] ApplyDistrustDamping(
        double[] positiveTrust,
        double[] distrust,
        IReadOnlySet<int> revokedNodes,
        double penalty)
    {
        var result = new double[positiveTrust.Length];
        var sum = 0.0;
        var clampedPenalty = Math.Max(0.0, penalty);
        for (var i = 0; i < result.Length; i++)
        {
            if (revokedNodes.Contains(i))
            {
                continue;
            }

            var damped = Math.Max(0.0, positiveTrust[i] - (clampedPenalty * distrust[i]));
            result[i] = damped;
            sum += damped;
        }

        if (sum > 0.0)
        {
            ScaleInPlace(result, 1.0 / sum);
        }

        return result;
    }

    private static double ComputeL1Delta(double[] a, double[] b)
    {
        var delta = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            delta += Math.Abs(a[i] - b[i]);
        }

        return delta;
    }

    private static void ScaleInPlace(double[] values, double factor)
    {
        for (var i = 0; i < values.Length; i++)
        {
            values[i] *= factor;
        }
    }
}
