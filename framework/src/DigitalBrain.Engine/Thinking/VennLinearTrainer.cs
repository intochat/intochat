using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

internal static class VennLinearTrainer
{
    public static (float[] Weights, float[] Biases) FitCosinePrototypes(
        IReadOnlyList<VennTrainingCase> cases, int[] trainIdx, Dictionary<NeuronTarget, int> branchToIndex, int branchCount, int dims)
    {
        var weights = new float[branchCount * dims];
        var weightSums = new double[branchCount];
        var accum = new double[branchCount * dims];
        foreach (var idx in trainIdx)
        {
            var c = cases[idx];
            var a = branchToIndex[c.Target];
            var w = Math.Max(0.05, c.OutcomeScore);
            weightSums[a] += w;
            for (var d = 0; d < dims; d++) { accum[(a * dims) + d] += c.Vector384[d] * w; }
        }
        for (var a = 0; a < branchCount; a++)
        {
            var rowSpan = weights.AsSpan(a * dims, dims);
            var denom = weightSums[a] > 0.0 ? weightSums[a] : 1.0;
            for (var d = 0; d < dims; d++) { rowSpan[d] = (float)(accum[(a * dims) + d] / denom); }
            VectorMath.NormalizeInPlace(rowSpan);
        }
        return (weights, new float[branchCount]);
    }

    public static (float[] Weights, float[] Biases) FitLinearChoice(
        IReadOnlyList<VennTrainingCase> cases, int[] trainIdx, int[] selectionIdx,
        Dictionary<NeuronTarget, int> branchToIndex, int branchCount, int dims, int maxEpochs)
    {
        var weights = new float[branchCount * dims];
        var biases = new float[branchCount];
        if (branchCount == 1) { biases[0] = 2.0f; return (weights, biases); }
        var gradW = new float[weights.Length];
        var gradB = new float[biases.Length];
        var bestW = (float[])weights.Clone();
        var bestB = (float[])biases.Clone();
        var bestLoss = double.PositiveInfinity;
        int stale = 0, epochs = Math.Clamp(maxEpochs, 10, 120);
        for (var epoch = 0; epoch < epochs; epoch++)
        {
            var lr = 0.25f * (0.5f * (1f + MathF.Cos(MathF.PI * epoch / epochs))) + 0.02f;
            AccumulateLinearGrads(cases, trainIdx, branchToIndex, branchCount, dims, weights, biases, gradW, gradB);
            ApplySgdStep(weights, biases, gradW, gradB, lr, 1f / Math.Max(1, trainIdx.Length), 1e-3f);
            var selLoss = ComputeLinearNll(cases, selectionIdx, branchToIndex, branchCount, dims, weights, biases);
            if (!TrackBest(selLoss, weights, biases, bestW, bestB, ref bestLoss, ref stale)) { break; }
        }
        return (bestW, bestB);
    }

    private static void AccumulateLinearGrads(
        IReadOnlyList<VennTrainingCase> cases, int[] trainIdx, Dictionary<NeuronTarget, int> branchToIndex,
        int branchCount, int dims, float[] weights, float[] biases, float[] gradW, float[] gradB)
    {
        Array.Clear(gradW);
        Array.Clear(gradB);
        var logits = new double[branchCount];
        var probs = new double[branchCount];
        foreach (var idx in trainIdx)
        {
            var c = cases[idx];
            var target = branchToIndex[c.Target];
            var sampleW = Math.Clamp(c.OutcomeScore, 0.1f, 2.0f);
            for (var a = 0; a < branchCount; a++) { logits[a] = VectorMath.Dot(c.Vector384, weights.AsSpan(a * dims, dims)) + biases[a]; }
            VennHeadCalibration.Softmax(logits, 1.0, probs);
            for (var a = 0; a < branchCount; a++)
            {
                var err = (float)((probs[a] - (a == target ? 1.0 : 0.0)) * sampleW);
                gradB[a] += err;
                for (var d = 0; d < dims; d++) { gradW[(a * dims) + d] += err * c.Vector384[d]; }
            }
        }
    }

    internal static void ApplySgdStep(float[] weights, float[] biases, float[] gradW, float[] gradB, float lr, float invScale, float l2)
    {
        for (var a = 0; a < biases.Length; a++) { biases[a] -= lr * (gradB[a] * invScale); }
        for (var i = 0; i < weights.Length; i++) { var w = weights[i]; weights[i] = w - (lr * ((gradW[i] * invScale) + (l2 * w))); }
    }

    internal static bool TrackBest(double selLoss, float[] weights, float[] biases, float[] bestW, float[] bestB, ref double bestLoss, ref int stale)
    {
        if (selLoss < bestLoss - 1e-5)
        {
            bestLoss = selLoss;
            Array.Copy(weights, bestW, weights.Length);
            Array.Copy(biases, bestB, biases.Length);
            stale = 0;
            return true;
        }
        return ++stale < 8;
    }

    private static double ComputeLinearNll(
        IReadOnlyList<VennTrainingCase> cases, int[] indices, Dictionary<NeuronTarget, int> branchToIndex,
        int branchCount, int dims, float[] weights, float[] biases)
    {
        var logits = new double[branchCount];
        var probs = new double[branchCount];
        var loss = 0.0;
        foreach (var idx in indices)
        {
            var c = cases[idx];
            for (var a = 0; a < branchCount; a++) { logits[a] = VectorMath.Dot(c.Vector384, weights.AsSpan(a * dims, dims)) + biases[a]; }
            VennHeadCalibration.Softmax(logits, 1.0, probs);
            loss -= Math.Log(Math.Max(1e-9, probs[branchToIndex[c.Target]]));
        }
        return loss / Math.Max(1, indices.Length);
    }
}
