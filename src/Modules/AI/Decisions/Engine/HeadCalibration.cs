namespace IntoChat.OS.Contracts.Decisions;

internal static class HeadCalibration
{
    public static float CalibrateTemperatureOnSelection(
        HeadKind kind, int dims, int actionCount, float[] weights, float[] biases,
        IReadOnlyList<DecisionTrainingCase> cases, int[] selectionIdx, Dictionary<string, int> actionToIndex)
    {
        if (selectionIdx.Length == 0 || actionCount <= 1) { return 1.0f; }
        var logitsPerCase = ComputeLogitsMatrix(kind, dims, actionCount, weights, biases, cases, selectionIdx);
        var targets = selectionIdx.Select(idx => actionToIndex[cases[idx].Action]).ToArray();
        var bestTemp = 1.0f;
        var bestLoss = double.PositiveInfinity;
        for (var step = 0; step <= 40; step++)
        {
            var t = 0.05f * MathF.Pow(100f, step / 40f);
            var loss = CalibrationObjective(logitsPerCase, targets, t);
            if (loss < bestLoss) { bestLoss = loss; bestTemp = t; }
        }
        return RefineTemperature(logitsPerCase, targets, Math.Max(0.05f, bestTemp * 0.7f), Math.Min(5.0f, bestTemp * 1.4f));
    }

    private static float RefineTemperature(double[][] logitsPerCase, int[] targets, float lo, float hi)
    {
        const float phi = 0.61803398875f;
        for (var iter = 0; iter < 16; iter++)
        {
            var m1 = hi - (phi * (hi - lo));
            var m2 = lo + (phi * (hi - lo));
            if (CalibrationObjective(logitsPerCase, targets, m1) < CalibrationObjective(logitsPerCase, targets, m2)) { hi = m2; }
            else { lo = m1; }
        }
        return Math.Clamp((lo + hi) * 0.5f, 0.05f, 5.0f);
    }

    public static (double ReportEce, bool IsCalibrated) EvaluateReportCalibration(
        HeadKind kind, int dims, int actionCount, float[] weights, float[] biases, float temperature,
        IReadOnlyList<DecisionTrainingCase> cases, int[] reportIdx, Dictionary<string, int> actionToIndex)
    {
        if (reportIdx.Length == 0) { return (0.0, false); }
        var logitsPerCase = ComputeLogitsMatrix(kind, dims, actionCount, weights, biases, cases, reportIdx);
        var confidences = new double[reportIdx.Length];
        var correctness = new bool[reportIdx.Length];
        var probs = new double[actionCount];
        for (var i = 0; i < reportIdx.Length; i++)
        {
            Softmax(logitsPerCase[i], temperature, probs);
            var (bestAction, bestProb) = ArgMax(probs);
            confidences[i] = bestProb;
            correctness[i] = bestAction == actionToIndex[cases[reportIdx[i]].Action];
        }
        var reportEce = VennHeadCompiler.ComputeExpectedCalibrationError(confidences, correctness, numBins: 10);
        if (reportIdx.Length < 10) { return (reportEce, false); }
        var p95 = BootstrapEce95(confidences, correctness);
        return (reportEce, reportEce <= VennHeadCompiler.MaxCalibratedEce && p95 <= VennHeadCompiler.MaxCalibratedEce * 1.65);
    }

    private static double BootstrapEce95(double[] confidences, bool[] correctness)
    {
        var rng = new Random(0x56454E4E);
        const int bootstrapSamples = 200;
        var bootEces = new double[bootstrapSamples];
        var sampleConf = new double[confidences.Length];
        var sampleCorr = new bool[confidences.Length];
        for (var b = 0; b < bootstrapSamples; b++)
        {
            for (var i = 0; i < confidences.Length; i++)
            {
                var pick = rng.Next(confidences.Length);
                sampleConf[i] = confidences[pick];
                sampleCorr[i] = correctness[pick];
            }
            bootEces[b] = VennHeadCompiler.ComputeExpectedCalibrationError(sampleConf, sampleCorr, numBins: 10);
        }
        Array.Sort(bootEces);
        return bootEces[(int)Math.Floor(0.95 * (bootstrapSamples - 1))];
    }

    private static double[][] ComputeLogitsMatrix(
        HeadKind kind, int dims, int actionCount, float[] weights, float[] biases, IReadOnlyList<DecisionTrainingCase> cases, int[] indices)
    {
        var matrix = new double[indices.Length][];
        Span<float> z = stackalloc float[CompiledDecisionHead.BilinearRank];
        var uLen = actionCount * CompiledDecisionHead.BilinearRank;
        for (var row = 0; row < indices.Length; row++)
        {
            matrix[row] = ScoreCaseRow(kind, dims, actionCount, uLen, weights, biases, cases[indices[row]].Features, z);
        }
        return matrix;
    }

    private static double[] ScoreCaseRow(
        HeadKind kind, int dims, int actionCount, int uLen, float[] weights, float[] biases, float[] x, Span<float> z)
    {
        var logits = new double[actionCount];
        if (kind == HeadKind.CosineAbstention)
        {
            var normX = x.ToArray();
            VectorKernels.NormalizeInPlace(normX);
            for (var a = 0; a < actionCount; a++) { logits[a] = VectorKernels.Dot(normX, weights.AsSpan(a * dims, dims)); }
            return logits;
        }
        if (kind == HeadKind.LinearChoice)
        {
            for (var a = 0; a < actionCount; a++) { logits[a] = VectorKernels.Dot(x, weights.AsSpan(a * dims, dims)) + biases[a]; }
            return logits;
        }
        for (var r = 0; r < CompiledDecisionHead.BilinearRank; r++) { z[r] = VectorKernels.Dot(x, weights.AsSpan(uLen + (r * dims), dims)); }
        for (var a = 0; a < actionCount; a++) { logits[a] = VectorKernels.Dot(weights.AsSpan(a * CompiledDecisionHead.BilinearRank, CompiledDecisionHead.BilinearRank), z) + biases[a]; }
        return logits;
    }

    private static double CalibrationObjective(double[][] logitsMatrix, int[] targets, float temperature)
    {
        var nll = 0.0;
        var probs = new double[logitsMatrix[0].Length];
        var confs = new double[logitsMatrix.Length];
        var corrs = new bool[logitsMatrix.Length];
        for (var i = 0; i < logitsMatrix.Length; i++)
        {
            Softmax(logitsMatrix[i], temperature, probs);
            nll -= Math.Log(Math.Max(1e-9, probs[targets[i]]));
            var (bestIdx, bestProb) = ArgMax(probs);
            confs[i] = bestProb;
            corrs[i] = bestIdx == targets[i];
        }
        return (nll / logitsMatrix.Length) + (0.25 * VennHeadCompiler.ComputeExpectedCalibrationError(confs, corrs, numBins: 10));
    }

    private static (int Index, double Prob) ArgMax(double[] probs)
    {
        var bestIdx = 0;
        var bestProb = probs[0];
        for (var a = 1; a < probs.Length; a++)
        {
            if (probs[a] > bestProb) { bestProb = probs[a]; bestIdx = a; }
        }
        return (bestIdx, bestProb);
    }

    public static void Softmax(double[] logits, double temperature, double[] destination)
    {
        var t = Math.Max(0.05, temperature);
        var max = logits[0];
        for (var i = 1; i < logits.Length; i++) { if (logits[i] > max) { max = logits[i]; } }
        var sum = 0.0;
        for (var i = 0; i < logits.Length; i++)
        {
            var e = Math.Exp((logits[i] - max) / t);
            destination[i] = e;
            sum += e;
        }
        if (sum > 0.0) { var inv = 1.0 / sum; for (var i = 0; i < logits.Length; i++) { destination[i] *= inv; } }
    }
}
