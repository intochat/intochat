using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

internal static class VennBilinearTrainer
{
    public const float MaxAwrExpClip = 20f;

    public static (float[] Weights, float[] Biases) FitRank16Bilinear(
        IReadOnlyList<VennTrainingCase> cases, int[] trainIdx, int[] selectionIdx,
        Dictionary<NeuronTarget, int> branchToIndex, int branchCount, int dims, bool isAwr, float tau, int maxEpochs)
    {
        var (weights, biases) = InitBilinearWeights(branchCount, dims);
        if (branchCount == 1) { biases[0] = 2.0f; return (weights, biases); }
        var sampleWeights = ComputeBilinearSampleWeights(cases, trainIdx, isAwr, tau);
        var gradW = new float[weights.Length];
        var gradB = new float[biases.Length];
        var bestW = (float[])weights.Clone();
        var bestB = (float[])biases.Clone();
        var bestLoss = double.PositiveInfinity;
        int stale = 0, epochs = Math.Clamp(maxEpochs, 10, 120);
        for (var epoch = 0; epoch < epochs; epoch++)
        {
            var lr = 0.18f * (0.5f * (1f + MathF.Cos(MathF.PI * epoch / epochs))) + 0.015f;
            var totalW = AccumulateBilinearGrads(cases, trainIdx, sampleWeights, branchToIndex, branchCount, dims, weights, biases, gradW, gradB);
            VennLinearTrainer.ApplySgdStep(weights, biases, gradW, gradB, lr, (float)(1.0 / Math.Max(1.0, totalW)), 1e-3f);
            var selLoss = ComputeBilinearNll(cases, selectionIdx, branchToIndex, branchCount, dims, weights, biases);
            if (!VennLinearTrainer.TrackBest(selLoss, weights, biases, bestW, bestB, ref bestLoss, ref stale)) { break; }
        }
        return (bestW, bestB);
    }

    private static (float[] Weights, float[] Biases) InitBilinearWeights(int branchCount, int dims)
    {
        const int rank = VennSynapse.BilinearRank;
        var uLen = branchCount * rank;
        var weights = new float[uLen + (rank * dims)];
        float invSqrtD = 1f / MathF.Sqrt(dims), invSqrtR = 1f / MathF.Sqrt(rank);
        for (var r = 0; r < rank; r++)
        {
            for (var d = 0; d < dims; d++)
            {
                var h = Mix64((ulong)(r + 1) * 0x9E3779B97F4A7C15UL + (ulong)(d + 1));
                weights[uLen + (r * dims) + d] = ((h & 1UL) == 0UL ? 1f : -1f) * (0.5f + (((h >> 8) & 0xFFUL) / 255.0f)) * invSqrtD;
            }
        }
        for (var a = 0; a < branchCount; a++)
        {
            for (var r = 0; r < rank; r++)
            {
                var h = Mix64((ulong)(a + 17) * 0xBF58476D1CE4E5B9UL + (ulong)(r + 3));
                weights[(a * rank) + r] = ((h & 1UL) == 0UL ? 1f : -1f) * (0.5f + (((h >> 8) & 0xFFUL) / 255.0f)) * invSqrtR;
            }
        }
        return (weights, new float[branchCount]);
    }

    private static float[] ComputeBilinearSampleWeights(IReadOnlyList<VennTrainingCase> cases, int[] trainIdx, bool isAwr, float tau)
    {
        var baseline = isAwr ? trainIdx.Average(idx => (double)cases[idx].OutcomeScore) : 0.0;
        var sampleWeights = new float[cases.Count];
        foreach (var idx in trainIdx)
        {
            var outcome = cases[idx].OutcomeScore;
            sampleWeights[idx] = isAwr
                ? MathF.Min(MathF.Exp(Math.Clamp((float)((outcome - baseline) / tau), -20f, 20f)), MaxAwrExpClip)
                : (outcome >= 0.0f ? 1.0f : 0.1f);
        }
        return sampleWeights;
    }

    private static double AccumulateBilinearGrads(
        IReadOnlyList<VennTrainingCase> cases, int[] trainIdx, float[] sampleWeights, Dictionary<NeuronTarget, int> branchToIndex,
        int branchCount, int dims, float[] weights, float[] biases, float[] gradW, float[] gradB)
    {
        Array.Clear(gradW);
        Array.Clear(gradB);
        const int rank = VennSynapse.BilinearRank;
        var uLen = branchCount * rank;
        var z = new float[rank];
        var dZ = new float[rank];
        var logits = new double[branchCount];
        var probs = new double[branchCount];
        var totalWeight = 0.0;
        foreach (var idx in trainIdx)
        {
            var c = cases[idx];
            var sw = sampleWeights[idx];
            totalWeight += sw;
            for (var r = 0; r < rank; r++) { z[r] = VectorMath.Dot(c.Vector384, weights.AsSpan(uLen + (r * dims), dims)); }
            for (var a = 0; a < branchCount; a++) { logits[a] = VectorMath.Dot(weights.AsSpan(a * rank, rank), z) + biases[a]; }
            VennHeadCalibration.Softmax(logits, 1.0, probs);
            BackpropBilinearCase(c.Vector384, branchToIndex[c.Target], sw, branchCount, dims, rank, uLen, weights, z, dZ, probs, gradW, gradB);
        }
        return totalWeight;
    }

    private static void BackpropBilinearCase(
        float[] x, int target, float sw, int branchCount, int dims, int rank, int uLen,
        float[] weights, float[] z, float[] dZ, double[] probs, float[] gradW, float[] gradB)
    {
        Array.Clear(dZ);
        for (var a = 0; a < branchCount; a++)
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

    private static double ComputeBilinearNll(
        IReadOnlyList<VennTrainingCase> cases, int[] indices, Dictionary<NeuronTarget, int> branchToIndex,
        int branchCount, int dims, float[] weights, float[] biases)
    {
        const int rank = VennSynapse.BilinearRank;
        var uLen = branchCount * rank;
        Span<float> z = stackalloc float[rank];
        var logits = new double[branchCount];
        var probs = new double[branchCount];
        var loss = 0.0;
        foreach (var idx in indices)
        {
            var c = cases[idx];
            for (var r = 0; r < rank; r++) { z[r] = VectorMath.Dot(c.Vector384, weights.AsSpan(uLen + (r * dims), dims)); }
            for (var a = 0; a < branchCount; a++) { logits[a] = VectorMath.Dot(weights.AsSpan(a * rank, rank), z) + biases[a]; }
            VennHeadCalibration.Softmax(logits, 1.0, probs);
            loss -= Math.Log(Math.Max(1e-9, probs[branchToIndex[c.Target]]));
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
