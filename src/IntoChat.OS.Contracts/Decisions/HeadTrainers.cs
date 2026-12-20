namespace IntoChat.OS.Contracts.Decisions;

internal static class HeadTrainers
{
    public static (float[] Weights, float[] Biases) FitCosinePrototypes(
        IReadOnlyList<DecisionTrainingCase> cases, int[] trainIdx, Dictionary<string, int> actionToIndex, int actionCount, int dims)
    {
        var weights = new float[actionCount * dims];
        var weightSums = new double[actionCount];
        var accum = new double[actionCount * dims];
        foreach (var idx in trainIdx)
        {
            var c = cases[idx];
            var a = actionToIndex[c.Action];
            var w = Math.Max(0.05, c.OutcomeScore);
            weightSums[a] += w;
            for (var d = 0; d < dims; d++) { accum[(a * dims) + d] += c.Features[d] * w; }
        }
        for (var a = 0; a < actionCount; a++)
        {
            var rowSpan = weights.AsSpan(a * dims, dims);
            var denom = weightSums[a] > 0.0 ? weightSums[a] : 1.0;
            for (var d = 0; d < dims; d++) { rowSpan[d] = (float)(accum[(a * dims) + d] / denom); }
            VectorKernels.NormalizeInPlace(rowSpan);
        }
        return (weights, new float[actionCount]);
    }

    public static (float[] Weights, float[] Biases) FitLinearChoice(
        IReadOnlyList<DecisionTrainingCase> cases, int[] trainIdx, int[] selectionIdx,
        Dictionary<string, int> actionToIndex, int actionCount, int dims, int maxEpochs)
    {
        var weights = new float[actionCount * dims];
        var biases = new float[actionCount];
        if (actionCount == 1) { biases[0] = 2.0f; return (weights, biases); }
        var gradW = new float[weights.Length];
        var gradB = new float[biases.Length];
        var bestW = (float[])weights.Clone();
        var bestB = (float[])biases.Clone();
        double bestLoss = double.PositiveInfinity;
        int stale = 0, epochs = Math.Clamp(maxEpochs, 10, 120);
        for (var epoch = 0; epoch < epochs; epoch++)
        {
            var lr = 0.25f * (0.5f * (1f + MathF.Cos(MathF.PI * epoch / epochs))) + 0.02f;
            AccumulateLinearGrads(cases, trainIdx, actionToIndex, actionCount, dims, weights, biases, gradW, gradB);
            ApplySgdStep(weights, biases, gradW, gradB, lr, 1f / Math.Max(1, trainIdx.Length), 1e-3f);
            var selLoss = ComputeLinearNll(cases, selectionIdx, actionToIndex, actionCount, dims, weights, biases);
            if (!TrackBest(selLoss, weights, biases, bestW, bestB, ref bestLoss, ref stale)) { break; }
        }
        return (bestW, bestB);
    }

    private static void AccumulateLinearGrads(
        IReadOnlyList<DecisionTrainingCase> cases, int[] trainIdx, Dictionary<string, int> actionToIndex,
        int actionCount, int dims, float[] weights, float[] biases, float[] gradW, float[] gradB)
    {
        Array.Clear(gradW);
        Array.Clear(gradB);
        var logits = new double[actionCount];
        var probs = new double[actionCount];
        foreach (var idx in trainIdx)
        {
            var c = cases[idx];
            var target = actionToIndex[c.Action];
            var sampleW = (float)Math.Clamp(c.OutcomeScore, 0.1, 2.0);
            for (var a = 0; a < actionCount; a++) { logits[a] = VectorKernels.Dot(c.Features, weights.AsSpan(a * dims, dims)) + biases[a]; }
            HeadCalibration.Softmax(logits, 1.0, probs);
            for (var a = 0; a < actionCount; a++)
            {
                var err = (float)((probs[a] - (a == target ? 1.0 : 0.0)) * sampleW);
                gradB[a] += err;
                for (var d = 0; d < dims; d++) { gradW[(a * dims) + d] += err * c.Features[d]; }
            }
        }
    }

    public static (float[] Weights, float[] Biases) FitRank16Bilinear(
        IReadOnlyList<DecisionTrainingCase> cases, int[] trainIdx, int[] selectionIdx,
        Dictionary<string, int> actionToIndex, int actionCount, int dims, bool isAwr, float tau, int maxEpochs)
    {
        var (weights, biases) = InitBilinearWeights(actionCount, dims);
        if (actionCount == 1) { biases[0] = 2.0f; return (weights, biases); }
        var sampleWeights = ComputeBilinearSampleWeights(cases, trainIdx, isAwr, tau);
        var gradW = new float[weights.Length];
        var gradB = new float[biases.Length];
        var bestW = (float[])weights.Clone();
        var bestB = (float[])biases.Clone();
        double bestLoss = double.PositiveInfinity;
        int stale = 0, epochs = Math.Clamp(maxEpochs, 10, 120);
        for (var epoch = 0; epoch < epochs; epoch++)
        {
            var lr = 0.18f * (0.5f * (1f + MathF.Cos(MathF.PI * epoch / epochs))) + 0.015f;
            var totalW = AccumulateBilinearGrads(cases, trainIdx, sampleWeights, actionToIndex, actionCount, dims, weights, biases, gradW, gradB);
            ApplySgdStep(weights, biases, gradW, gradB, lr, (float)(1.0 / Math.Max(1.0, totalW)), 1e-3f);
            var selLoss = ComputeBilinearNll(cases, selectionIdx, actionToIndex, actionCount, dims, weights, biases);
            if (!TrackBest(selLoss, weights, biases, bestW, bestB, ref bestLoss, ref stale)) { break; }
        }
        return (bestW, bestB);
    }

    private static (float[] Weights, float[] Biases) InitBilinearWeights(int actionCount, int dims)
    {
        const int rank = CompiledDecisionHead.BilinearRank;
        var uLen = actionCount * rank;
        var weights = new float[uLen + (rank * dims)];
        float invSqrtD = 1f / MathF.Sqrt(dims), invSqrtR = 1f / MathF.Sqrt(rank);
        for (var r = 0; r < rank; r++)
        {
            for (var d = 0; d < dims; d++)
            {
                var h = Mix64((ulong)(r + 1) * 0x9E3779B97F4A7C15UL + (ulong)(d + 1));
                weights[uLen + (r * dims) + d] = ((h & 1UL) == 0UL ? 1f : -1f) * (0.5f + ((h >> 8) & 0xFFUL) / 255.0f) * invSqrtD;
            }
        }
        for (var a = 0; a < actionCount; a++)
        {
            for (var r = 0; r < rank; r++)
            {
                var h = Mix64((ulong)(a + 17) * 0xBF58476D1CE4E5B9UL + (ulong)(r + 3));
                weights[(a * rank) + r] = ((h & 1UL) == 0UL ? 1f : -1f) * (0.5f + ((h >> 8) & 0xFFUL) / 255.0f) * invSqrtR;
            }
        }
        return (weights, new float[actionCount]);
    }

    private static float[] ComputeBilinearSampleWeights(IReadOnlyList<DecisionTrainingCase> cases, int[] trainIdx, bool isAwr, float tau)
    {
        var baseline = isAwr ? trainIdx.Average(idx => cases[idx].OutcomeScore) : 0.0;
        var sampleWeights = new float[cases.Count];
        foreach (var idx in trainIdx)
        {
            var outcome = cases[idx].OutcomeScore;
            sampleWeights[idx] = isAwr
                ? MathF.Min(MathF.Exp(Math.Clamp((float)((outcome - baseline) / tau), -20f, 20f)), VennHeadCompiler.MaxAwrExpClip)
                : (outcome >= 0.0 ? 1.0f : 0.1f);
        }
        return sampleWeights;
    }

    private static double AccumulateBilinearGrads(
        IReadOnlyList<DecisionTrainingCase> cases, int[] trainIdx, float[] sampleWeights, Dictionary<string, int> actionToIndex,
        int actionCount, int dims, float[] weights, float[] biases, float[] gradW, float[] gradB)
    {
        Array.Clear(gradW);
        Array.Clear(gradB);
        const int rank = CompiledDecisionHead.BilinearRank;
        var uLen = actionCount * rank;
        var z = new float[rank];
        var dZ = new float[rank];
        var logits = new double[actionCount];
        var probs = new double[actionCount];
        var totalWeight = 0.0;
        foreach (var idx in trainIdx)
        {
            var c = cases[idx];
            var sw = sampleWeights[idx];
            totalWeight += sw;
            for (var r = 0; r < rank; r++) { z[r] = VectorKernels.Dot(c.Features, weights.AsSpan(uLen + (r * dims), dims)); }
            for (var a = 0; a < actionCount; a++) { logits[a] = VectorKernels.Dot(weights.AsSpan(a * rank, rank), z) + biases[a]; }
            HeadCalibration.Softmax(logits, 1.0, probs);
            BackpropBilinearCase(c.Features, actionToIndex[c.Action], sw, actionCount, dims, rank, uLen, weights, z, dZ, probs, gradW, gradB);
        }
        return totalWeight;
    }

    private static void BackpropBilinearCase(
        float[] x, int target, float sw, int actionCount, int dims, int rank, int uLen,
        float[] weights, float[] z, float[] dZ, double[] probs, float[] gradW, float[] gradB)
    {
        Array.Clear(dZ);
        for (var a = 0; a < actionCount; a++)
        {
            var err = (float)((probs[a] - (a == target ? 1.0 : 0.0)) * sw);
            gradB[a] += err;
            var uOff = a * rank;
            for (var r = 0; r < rank; r++) { gradW[uOff + r] += err * z[r]; dZ[r] += err * weights[uOff + r]; }
        }
        for (var r = 0; r < rank; r++)
        {
            if (MathF.Abs(dZ[r]) <= 1e-9f) { continue; }
            var vOff = uLen + (r * dims);
            for (var d = 0; d < dims; d++) { gradW[vOff + d] += dZ[r] * x[d]; }
        }
    }

    private static void ApplySgdStep(float[] weights, float[] biases, float[] gradW, float[] gradB, float lr, float invScale, float l2)
    {
        for (var a = 0; a < biases.Length; a++) { biases[a] -= lr * (gradB[a] * invScale); }
        for (var i = 0; i < weights.Length; i++) { var w = weights[i]; weights[i] = w - (lr * ((gradW[i] * invScale) + (l2 * w))); }
    }

    private static bool TrackBest(double selLoss, float[] weights, float[] biases, float[] bestW, float[] bestB, ref double bestLoss, ref int stale)
    {
        if (selLoss < bestLoss - 1e-5)
        {
            bestLoss = selLoss; Array.Copy(weights, bestW, weights.Length); Array.Copy(biases, bestB, biases.Length); stale = 0; return true;
        }
        return ++stale < 8;
    }

    private static double ComputeLinearNll(
        IReadOnlyList<DecisionTrainingCase> cases, int[] indices, Dictionary<string, int> actionToIndex,
        int actionCount, int dims, float[] weights, float[] biases)
    {
        var logits = new double[actionCount];
        var probs = new double[actionCount];
        var loss = 0.0;
        foreach (var idx in indices)
        {
            var c = cases[idx];
            for (var a = 0; a < actionCount; a++) { logits[a] = VectorKernels.Dot(c.Features, weights.AsSpan(a * dims, dims)) + biases[a]; }
            HeadCalibration.Softmax(logits, 1.0, probs);
            loss -= Math.Log(Math.Max(1e-9, probs[actionToIndex[c.Action]]));
        }
        return loss / Math.Max(1, indices.Length);
    }

    private static double ComputeBilinearNll(
        IReadOnlyList<DecisionTrainingCase> cases, int[] indices, Dictionary<string, int> actionToIndex,
        int actionCount, int dims, float[] weights, float[] biases)
    {
        const int rank = CompiledDecisionHead.BilinearRank;
        var uLen = actionCount * rank;
        Span<float> z = stackalloc float[rank];
        var logits = new double[actionCount];
        var probs = new double[actionCount];
        var loss = 0.0;
        foreach (var idx in indices)
        {
            var c = cases[idx];
            for (var r = 0; r < rank; r++) { z[r] = VectorKernels.Dot(c.Features, weights.AsSpan(uLen + (r * dims), dims)); }
            for (var a = 0; a < actionCount; a++) { logits[a] = VectorKernels.Dot(weights.AsSpan(a * rank, rank), z) + biases[a]; }
            HeadCalibration.Softmax(logits, 1.0, probs);
            loss -= Math.Log(Math.Max(1e-9, probs[actionToIndex[c.Action]]));
        }
        return loss / Math.Max(1, indices.Length);
    }

    private static ulong Mix64(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
