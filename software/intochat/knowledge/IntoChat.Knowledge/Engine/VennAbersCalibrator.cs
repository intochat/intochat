namespace IntoChat.Knowledge.Engine;

/// <summary>
/// Multi-probabilistic Venn-Abers interval [P0, P1] with width and midpoint.
/// </summary>
public readonly record struct VennAbersInterval(double P0, double P1)
{
    public double Width => Math.Abs(P1 - P0);
    public double Midpoint => 0.5 * (P0 + P1);
}

/// <summary>
/// Distribution-free Venn-Abers probability calibrator backed by the
/// Pool-Adjacent-Violators Algorithm (PAVA) for isotonic regression.
/// </summary>
public static class VennAbersCalibrator
{
    /// <summary>
    /// Fits a non-decreasing isotonic regression via PAVA, returning fitted
    /// probabilities aligned with the input <paramref name="scores"/> order.
    /// </summary>
    public static double[] FitIsotonic(ReadOnlySpan<double> scores, ReadOnlySpan<double> labels)
    {
        if (scores.Length != labels.Length)
        {
            throw new ArgumentException("Scores and labels must have identical length.");
        }

        var n = scores.Length;
        if (n == 0)
        {
            return [];
        }

        var order = new int[n];
        for (var i = 0; i < n; i++)
        {
            order[i] = i;
        }

        var scoreCopy = scores.ToArray();
        Array.Sort(scoreCopy, order);

        var sortedLabels = new double[n];
        for (var i = 0; i < n; i++)
        {
            sortedLabels[i] = labels[order[i]];
        }

        var fittedSorted = RunPava(sortedLabels);
        var fitted = new double[n];
        for (var i = 0; i < n; i++)
        {
            fitted[order[i]] = fittedSorted[i];
        }

        return fitted;
    }

    /// <summary>
    /// Computes the Venn-Abers multiprobabilistic interval [P0, P1] for
    /// <paramref name="candidateScore"/> against calibration data.
    /// </summary>
    public static VennAbersInterval Calibrate(
        ReadOnlySpan<double> calScores,
        ReadOnlySpan<double> calLabels,
        double candidateScore)
    {
        if (calScores.Length != calLabels.Length)
        {
            throw new ArgumentException("Calibration scores and labels must have identical length.");
        }

        var n = calScores.Length;
        if (n == 0)
        {
            return new VennAbersInterval(0.0, 1.0);
        }

        var p0 = EvaluateCandidate(calScores, calLabels, candidateScore, 0.0);
        var p1 = EvaluateCandidate(calScores, calLabels, candidateScore, 1.0);
        return p0 <= p1 ? new VennAbersInterval(p0, p1) : new VennAbersInterval(p1, p0);
    }

    /// <summary>
    /// Computes Expected Calibration Error (ECE) over <paramref name="bins"/> equal-width bins.
    /// </summary>
    public static double ComputeEce(
        ReadOnlySpan<double> probabilities,
        ReadOnlySpan<double> labels,
        int bins = 10)
    {
        if (probabilities.Length != labels.Length)
        {
            throw new ArgumentException("Probabilities and labels must have identical length.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bins, 0);
        var n = probabilities.Length;
        if (n == 0)
        {
            return 0.0;
        }

        var counts = new int[bins];
        var sumProb = new double[bins];
        var sumLabel = new double[bins];

        for (var i = 0; i < n; i++)
        {
            var p = Math.Clamp(probabilities[i], 0.0, 1.0);
            var bin = Math.Min((int)(p * bins), bins - 1);
            counts[bin]++;
            sumProb[bin] += p;
            sumLabel[bin] += labels[i];
        }

        var ece = 0.0;
        for (var b = 0; b < bins; b++)
        {
            if (counts[b] == 0)
            {
                continue;
            }

            var avgProb = sumProb[b] / counts[b];
            var avgLabel = sumLabel[b] / counts[b];
            ece += ((double)counts[b] / n) * Math.Abs(avgProb - avgLabel);
        }

        return ece;
    }

    private static double EvaluateCandidate(
        ReadOnlySpan<double> calScores,
        ReadOnlySpan<double> calLabels,
        double candidateScore,
        double candidateLabel)
    {
        var n = calScores.Length;
        var scores = new double[n + 1];
        var labels = new double[n + 1];
        calScores.CopyTo(scores);
        calLabels.CopyTo(labels);
        scores[n] = candidateScore;
        labels[n] = candidateLabel;

        var fitted = FitIsotonic(scores, labels);
        return Math.Clamp(fitted[n], 0.0, 1.0);
    }

    private static double[] RunPava(ReadOnlySpan<double> y)
    {
        var n = y.Length;
        var blockSum = new double[n];
        var blockCount = new int[n];
        var top = 0;

        for (var i = 0; i < n; i++)
        {
            blockSum[top] = y[i];
            blockCount[top] = 1;
            top++;

            while (top >= 2 &&
                   (blockSum[top - 2] / blockCount[top - 2]) > (blockSum[top - 1] / blockCount[top - 1]))
            {
                blockSum[top - 2] += blockSum[top - 1];
                blockCount[top - 2] += blockCount[top - 1];
                top--;
            }
        }

        var result = new double[n];
        var idx = 0;
        for (var b = 0; b < top; b++)
        {
            var avg = blockSum[b] / blockCount[b];
            for (var k = 0; k < blockCount[b]; k++)
            {
                result[idx++] = avg;
            }
        }

        return result;
    }
}
