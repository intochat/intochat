using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

public static class VennHeadCalibration
{
    public const int ChunkSize = 64;
    public const double MaxCalibratedEce = 0.08;

    public static (int[] Train, int[] Selection, int[] Report) SplitInsertionChunks(int totalCount)
    {
        if (totalCount <= 0) { return ([], [], []); }
        if (totalCount < 5) { var all = Enumerable.Range(0, totalCount).ToArray(); return (all, all, all); }
        var train = new List<int>(totalCount);
        var selection = new List<int>(totalCount / 4);
        var report = new List<int>(totalCount / 4);
        for (var chunkStart = 0; chunkStart < totalCount; chunkStart += ChunkSize)
        {
            SplitChunk(chunkStart, Math.Min(ChunkSize, totalCount - chunkStart), train, selection, report);
        }
        if (selection.Count == 0) { selection.Add(train[^1]); }
        if (report.Count == 0) { report.Add(selection[^1]); }
        return ([.. train], [.. selection], [.. report]);
    }

    private static void SplitChunk(int chunkStart, int chunkLen, List<int> train, List<int> selection, List<int> report)
    {
        if (chunkLen < 5)
        {
            for (var i = 0; i < chunkLen; i++)
            {
                var target = (i % 5) switch { < 3 => train, 3 => selection, _ => report };
                target.Add(chunkStart + i);
            }
            return;
        }
        var trainCount = chunkLen == ChunkSize ? 38 : (int)Math.Floor(chunkLen * 0.60);
        var remaining = chunkLen - trainCount;
        var selCount = (remaining + 1) / 2;
        for (var i = 0; i < trainCount; i++) { train.Add(chunkStart + i); }
        for (var i = 0; i < selCount; i++) { selection.Add(chunkStart + trainCount + i); }
        for (var i = 0; i < remaining - selCount; i++) { report.Add(chunkStart + trainCount + selCount + i); }
    }

    public static double ComputeExpectedCalibrationError(IReadOnlyList<double> confidences, IReadOnlyList<bool> correctness, int numBins = 10)
    {
        if (confidences.Count == 0 || confidences.Count != correctness.Count) { return 0.0; }
        var bins = Math.Max(1, numBins);
        var counts = new int[bins];
        var confSum = new double[bins];
        var accSum = new double[bins];
        for (var i = 0; i < confidences.Count; i++)
        {
            var conf = Math.Clamp(confidences[i], 0.0, 1.0);
            var b = Math.Min(bins - 1, (int)(conf * bins));
            counts[b]++;
            confSum[b] += conf;
            if (correctness[i]) { accSum[b] += 1.0; }
        }
        var ece = 0.0;
        for (var b = 0; b < bins; b++)
        {
            if (counts[b] > 0) { ece += counts[b] / (double)confidences.Count * Math.Abs((accSum[b] / counts[b]) - (confSum[b] / counts[b])); }
        }
        return ece;
    }

    public static float CalibrateTemperatureOnSelection(
        VennHeadKind kind, int dims, int branchCount, float[] weights, float[] biases,
        IReadOnlyList<VennTrainingCase> cases, int[] selectionIdx, Dictionary<NeuronTarget, int> branchToIndex)
    {
        if (selectionIdx.Length == 0 || branchCount <= 1) { return 1.0f; }
        var logitsPerCase = ComputeLogitsMatrix(kind, dims, branchCount, weights, biases, cases, selectionIdx);
        var targets = selectionIdx.Select(idx => branchToIndex[cases[idx].Target]).ToArray();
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
        VennHeadKind kind, int dims, int branchCount, float[] weights, float[] biases, float temperature,
        IReadOnlyList<VennTrainingCase> cases, int[] reportIdx, Dictionary<NeuronTarget, int> branchToIndex)
    {
        if (reportIdx.Length == 0) { return (0.0, false); }
        var logitsPerCase = ComputeLogitsMatrix(kind, dims, branchCount, weights, biases, cases, reportIdx);
        var confidences = new double[reportIdx.Length];
        var correctness = new bool[reportIdx.Length];
        var probs = new double[branchCount];
        for (var i = 0; i < reportIdx.Length; i++)
        {
            Softmax(logitsPerCase[i], temperature, probs);
            var (bestBranch, bestProb) = ArgMax(probs);
            confidences[i] = bestProb;
            correctness[i] = bestBranch == branchToIndex[cases[reportIdx[i]].Target];
        }
        var reportEce = ComputeExpectedCalibrationError(confidences, correctness, numBins: 10);
        if (reportIdx.Length < 10) { return (reportEce, false); }
        var p95 = BootstrapEce95(confidences, correctness);
        return (reportEce, reportEce <= MaxCalibratedEce && p95 <= MaxCalibratedEce * 1.65);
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
            bootEces[b] = ComputeExpectedCalibrationError(sampleConf, sampleCorr, numBins: 10);
        }
        Array.Sort(bootEces);
        return bootEces[(int)Math.Floor(0.95 * (bootstrapSamples - 1))];
    }

    private static double[][] ComputeLogitsMatrix(
        VennHeadKind kind, int dims, int branchCount, float[] weights, float[] biases, IReadOnlyList<VennTrainingCase> cases, int[] indices)
    {
        var matrix = new double[indices.Length][];
        Span<float> z = stackalloc float[VennSynapse.BilinearRank];
        var uLen = branchCount * VennSynapse.BilinearRank;
        for (var row = 0; row < indices.Length; row++)
        {
            matrix[row] = ScoreCaseRow(kind, dims, branchCount, uLen, weights, biases, cases[indices[row]].Vector384, z);
        }
        return matrix;
    }

    private static double[] ScoreCaseRow(
        VennHeadKind kind, int dims, int branchCount, int uLen, float[] weights, float[] biases, float[] x, Span<float> z)
    {
        var logits = new double[branchCount];
        if (kind == VennHeadKind.CosineAbstention)
        {
            var normX = x.ToArray();
            VectorMath.NormalizeInPlace(normX);
            for (var a = 0; a < branchCount; a++) { logits[a] = VectorMath.Dot(normX, weights.AsSpan(a * dims, dims)); }
            return logits;
        }
        if (kind == VennHeadKind.LinearChoice)
        {
            for (var a = 0; a < branchCount; a++) { logits[a] = VectorMath.Dot(x, weights.AsSpan(a * dims, dims)) + biases[a]; }
            return logits;
        }
        for (var r = 0; r < VennSynapse.BilinearRank; r++) { z[r] = VectorMath.Dot(x, weights.AsSpan(uLen + (r * dims), dims)); }
        for (var a = 0; a < branchCount; a++) { logits[a] = VectorMath.Dot(weights.AsSpan(a * VennSynapse.BilinearRank, VennSynapse.BilinearRank), z) + biases[a]; }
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
        return (nll / logitsMatrix.Length) + (0.25 * ComputeExpectedCalibrationError(confs, corrs, numBins: 10));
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
