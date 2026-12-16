namespace DigitalBrain.Decisions;

public sealed record DecisionTrainingCase(
    string Action,
    float[] Features,
    double OutcomeScore,
    VectorTag? Tag = null);

/// <summary>
/// Deterministic CPU compiler for <see cref="CompiledDecisionHead"/> supporting
/// <see cref="HeadKind.LinearChoice"/>, <see cref="HeadKind.CosineAbstention"/>,
/// <see cref="HeadKind.Rank16BilinearAwr"/> (Advantage-Weighted Regression with advantage exponent clipped at <c>20f</c>),
/// and <see cref="HeadKind.Rank16BilinearBc"/> (Behavior Cloning) across 64-case insertion chunks
/// (60% train / 20% early-stop selection / 20% report), out-of-fold selection temperature calibration,
/// and report-slice ECE bootstrap bound verification.
/// </summary>
public static class VennHeadCompiler
{
    public const int ChunkSize = 64;
    public const float MaxAwrExpClip = 20f;
    public const double MaxCalibratedEce = 0.08;

    public static CompiledDecisionHead Compile(
        string headId,
        string domain,
        HeadKind kind,
        VectorTag tag,
        IReadOnlyList<DecisionTrainingCase> cases,
        float abstentionThreshold = 0.55f,
        float awrTau = 0.25f,
        int maxEpochs = 60)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(headId);
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(cases);

        if (cases.Count == 0)
        {
            throw new ArgumentException("At least one training case is required to compile a decision head.", nameof(cases));
        }

        foreach (var c in cases)
        {
            if (c.Tag is not null)
            {
                tag.EnsureCompatible(c.Tag);
            }

            if (c.Features is null || c.Features.Length != tag.Dimensions)
            {
                throw new ArgumentException(
                    $"Training case for action '{c.Action}' has dimension {c.Features?.Length ?? 0}, expected {tag.Dimensions}.",
                    nameof(cases));
            }
        }

        var actions = cases
            .Select(static c => c.Action)
            .Where(static a => !string.IsNullOrWhiteSpace(a))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static a => a, StringComparer.Ordinal)
            .ToArray();

        if (actions.Length == 0)
        {
            throw new ArgumentException("Training cases must declare at least one non-empty action.", nameof(cases));
        }

        var actionToIndex = new Dictionary<string, int>(actions.Length, StringComparer.Ordinal);
        for (var i = 0; i < actions.Length; i++)
        {
            actionToIndex[actions[i]] = i;
        }

        var (trainIdx, selectionIdx, reportIdx) = SplitInsertionChunks(cases.Count);
        var threshold = Math.Clamp(abstentionThreshold, 0.05f, 0.99f);

        float[] weights;
        float[] biases;
        if (kind == HeadKind.CosineAbstention)
        {
            (weights, biases) = FitCosinePrototypes(cases, trainIdx, actionToIndex, actions.Length, tag.Dimensions);
        }
        else if (kind == HeadKind.LinearChoice)
        {
            (weights, biases) = FitLinearChoice(cases, trainIdx, selectionIdx, actionToIndex, actions.Length, tag.Dimensions, maxEpochs);
        }
        else
        {
            var isAwr = kind == HeadKind.Rank16BilinearAwr;
            (weights, biases) = FitRank16Bilinear(
                cases,
                trainIdx,
                selectionIdx,
                actionToIndex,
                actions.Length,
                tag.Dimensions,
                isAwr,
                Math.Max(0.05f, awrTau),
                maxEpochs);
        }

        var calibratedTemp = CalibrateTemperatureOnSelection(
            kind,
            tag.Dimensions,
            actions.Length,
            weights,
            biases,
            cases,
            selectionIdx,
            actionToIndex);

        var (reportEce, isCalibrated) = EvaluateReportCalibration(
            kind,
            tag.Dimensions,
            actions.Length,
            weights,
            biases,
            calibratedTemp,
            cases,
            reportIdx,
            actionToIndex);

        var sha = CompiledDecisionHead.ComputeWeightsSha256(
            kind,
            tag,
            actions,
            weights,
            biases,
            calibratedTemp,
            threshold);

        return new CompiledDecisionHead(
            headId,
            domain,
            kind,
            tag,
            actions,
            weights,
            biases,
            calibratedTemp,
            threshold,
            reportEce,
            isCalibrated,
            sha);
    }

    /// <summary>
    /// Splits insertion-ordered cases in deterministic 64-case chunks (60% train / 20% selection / 20% report).
    /// </summary>
    public static (int[] Train, int[] Selection, int[] Report) SplitInsertionChunks(int totalCount)
    {
        if (totalCount <= 0)
        {
            return ([], [], []);
        }

        if (totalCount < 5)
        {
            var all = Enumerable.Range(0, totalCount).ToArray();
            return (all, all, all);
        }

        var train = new List<int>(totalCount);
        var selection = new List<int>(totalCount / 4);
        var report = new List<int>(totalCount / 4);

        for (var chunkStart = 0; chunkStart < totalCount; chunkStart += ChunkSize)
        {
            var chunkLen = Math.Min(ChunkSize, totalCount - chunkStart);
            if (chunkLen < 5)
            {
                // Distribute small tail cleanly so train/sel/report ratios stay balanced
                for (var i = 0; i < chunkLen; i++)
                {
                    var mod = i % 5;
                    if (mod < 3)
                    {
                        train.Add(chunkStart + i);
                    }
                    else if (mod == 3)
                    {
                        selection.Add(chunkStart + i);
                    }
                    else
                    {
                        report.Add(chunkStart + i);
                    }
                }

                continue;
            }

            var trainCount = (int)Math.Floor(chunkLen * 0.60);
            if (chunkLen == ChunkSize)
            {
                trainCount = 38;
            }

            var remaining = chunkLen - trainCount;
            var selCount = (remaining + 1) / 2;
            var repCount = remaining - selCount;

            for (var i = 0; i < trainCount; i++)
            {
                train.Add(chunkStart + i);
            }

            for (var i = 0; i < selCount; i++)
            {
                selection.Add(chunkStart + trainCount + i);
            }

            for (var i = 0; i < repCount; i++)
            {
                report.Add(chunkStart + trainCount + selCount + i);
            }
        }

        if (selection.Count == 0)
        {
            selection.Add(train[^1]);
        }

        if (report.Count == 0)
        {
            report.Add(selection[^1]);
        }

        return ([.. train], [.. selection], [.. report]);
    }

    public static double ComputeExpectedCalibrationError(
        IReadOnlyList<double> confidences,
        IReadOnlyList<bool> correctness,
        int numBins = 10)
    {
        if (confidences.Count == 0 || confidences.Count != correctness.Count)
        {
            return 0.0;
        }

        var bins = Math.Max(1, numBins);
        var binCounts = new int[bins];
        var binConfSum = new double[bins];
        var binAccSum = new double[bins];

        for (var i = 0; i < confidences.Count; i++)
        {
            var conf = Math.Clamp(confidences[i], 0.0, 1.0);
            var b = Math.Min(bins - 1, (int)(conf * bins));
            binCounts[b]++;
            binConfSum[b] += conf;
            if (correctness[i])
            {
                binAccSum[b] += 1.0;
            }
        }

        var n = (double)confidences.Count;
        var ece = 0.0;
        for (var b = 0; b < bins; b++)
        {
            if (binCounts[b] == 0)
            {
                continue;
            }

            var avgConf = binConfSum[b] / binCounts[b];
            var avgAcc = binAccSum[b] / binCounts[b];
            ece += (binCounts[b] / n) * Math.Abs(avgAcc - avgConf);
        }

        return ece;
    }

    private static (float[] Weights, float[] Biases) FitCosinePrototypes(
        IReadOnlyList<DecisionTrainingCase> cases,
        int[] trainIdx,
        Dictionary<string, int> actionToIndex,
        int actionCount,
        int dims)
    {
        var weights = new float[actionCount * dims];
        var biases = new float[actionCount];
        var weightSums = new double[actionCount];
        var accum = new double[actionCount * dims];

        foreach (var idx in trainIdx)
        {
            var c = cases[idx];
            var a = actionToIndex[c.Action];
            var w = Math.Max(0.05, c.OutcomeScore);
            weightSums[a] += w;
            var rowOff = a * dims;
            for (var d = 0; d < dims; d++)
            {
                accum[rowOff + d] += c.Features[d] * w;
            }
        }

        for (var a = 0; a < actionCount; a++)
        {
            var rowOff = a * dims;
            var rowSpan = weights.AsSpan(rowOff, dims);
            var denom = weightSums[a] > 0.0 ? weightSums[a] : 1.0;
            for (var d = 0; d < dims; d++)
            {
                rowSpan[d] = (float)(accum[rowOff + d] / denom);
            }

            SimdOutcomeSlab.NormalizeInPlace(rowSpan);
        }

        return (weights, biases);
    }

    private static (float[] Weights, float[] Biases) FitLinearChoice(
        IReadOnlyList<DecisionTrainingCase> cases,
        int[] trainIdx,
        int[] selectionIdx,
        Dictionary<string, int> actionToIndex,
        int actionCount,
        int dims,
        int maxEpochs)
    {
        var weights = new float[actionCount * dims];
        var biases = new float[actionCount];
        if (actionCount == 1)
        {
            biases[0] = 2.0f;
            return (weights, biases);
        }

        var gradW = new float[weights.Length];
        var gradB = new float[biases.Length];
        var bestW = (float[])weights.Clone();
        var bestB = (float[])biases.Clone();
        var bestSelLoss = double.PositiveInfinity;
        var staleEpochs = 0;

        var logits = new double[actionCount];
        var probs = new double[actionCount];
        var epochs = Math.Clamp(maxEpochs, 10, 120);
        const float l2 = 1e-3f;

        for (var epoch = 0; epoch < epochs; epoch++)
        {
            var lr = 0.25f * (0.5f * (1f + MathF.Cos(MathF.PI * epoch / epochs))) + 0.02f;
            Array.Clear(gradW);
            Array.Clear(gradB);

            foreach (var idx in trainIdx)
            {
                var c = cases[idx];
                var target = actionToIndex[c.Action];
                var sampleW = (float)Math.Clamp(c.OutcomeScore, 0.1, 2.0);
                var x = c.Features;

                for (var a = 0; a < actionCount; a++)
                {
                    logits[a] = SimdOutcomeSlab.Dot(x, weights.AsSpan(a * dims, dims)) + biases[a];
                }

                Softmax(logits, 1.0, probs);

                for (var a = 0; a < actionCount; a++)
                {
                    var err = (float)((probs[a] - (a == target ? 1.0 : 0.0)) * sampleW);
                    gradB[a] += err;
                    var rowOff = a * dims;
                    for (var d = 0; d < dims; d++)
                    {
                        gradW[rowOff + d] += err * x[d];
                    }
                }
            }

            var invN = 1f / Math.Max(1, trainIdx.Length);
            for (var a = 0; a < actionCount; a++)
            {
                biases[a] -= lr * (gradB[a] * invN);
                var rowOff = a * dims;
                for (var d = 0; d < dims; d++)
                {
                    var w = weights[rowOff + d];
                    weights[rowOff + d] = w - (lr * ((gradW[rowOff + d] * invN) + (l2 * w)));
                }
            }

            var selLoss = ComputeLinearNll(cases, selectionIdx, actionToIndex, actionCount, dims, weights, biases);
            if (selLoss < bestSelLoss - 1e-5)
            {
                bestSelLoss = selLoss;
                Array.Copy(weights, bestW, weights.Length);
                Array.Copy(biases, bestB, biases.Length);
                staleEpochs = 0;
            }
            else if (++staleEpochs >= 8)
            {
                break;
            }
        }

        return (bestW, bestB);
    }

    private static (float[] Weights, float[] Biases) FitRank16Bilinear(
        IReadOnlyList<DecisionTrainingCase> cases,
        int[] trainIdx,
        int[] selectionIdx,
        Dictionary<string, int> actionToIndex,
        int actionCount,
        int dims,
        bool isAwr,
        float tau,
        int maxEpochs)
    {
        const int rank = CompiledDecisionHead.BilinearRank;
        var uLen = actionCount * rank;
        var vLen = rank * dims;
        var weights = new float[uLen + vLen];
        var biases = new float[actionCount];

        // Deterministic orthogonal-like initialization of V[rank * dims] and U[actionCount * rank]
        var invSqrtD = 1f / MathF.Sqrt(dims);
        var invSqrtR = 1f / MathF.Sqrt(rank);
        for (var r = 0; r < rank; r++)
        {
            for (var d = 0; d < dims; d++)
            {
                var h = Mix64((ulong)(r + 1) * 0x9E3779B97F4A7C15UL + (ulong)(d + 1));
                var sign = (h & 1UL) == 0UL ? 1f : -1f;
                var mag = 0.5f + ((h >> 8) & 0xFFUL) / 255.0f;
                weights[uLen + (r * dims) + d] = sign * mag * invSqrtD;
            }
        }

        for (var a = 0; a < actionCount; a++)
        {
            for (var r = 0; r < rank; r++)
            {
                var h = Mix64((ulong)(a + 17) * 0xBF58476D1CE4E5B9UL + (ulong)(r + 3));
                var sign = (h & 1UL) == 0UL ? 1f : -1f;
                var mag = 0.5f + ((h >> 8) & 0xFFUL) / 255.0f;
                weights[(a * rank) + r] = sign * mag * invSqrtR;
            }
        }

        if (actionCount == 1)
        {
            biases[0] = 2.0f;
            return (weights, biases);
        }

        // Compute baseline on train split for Advantage-Weighted Regression: exp(sign * (outcome - baseline) / tau) clipped at 20f
        var baseline = 0.0;
        if (isAwr)
        {
            foreach (var idx in trainIdx)
            {
                baseline += cases[idx].OutcomeScore;
            }

            baseline /= Math.Max(1, trainIdx.Length);
        }

        var sampleWeights = new float[cases.Count];
        const float signFactor = 1.0f;
        foreach (var idx in trainIdx)
        {
            var outcome = cases[idx].OutcomeScore;
            if (isAwr)
            {
                var exponent = Math.Clamp(signFactor * (float)((outcome - baseline) / tau), -20f, 20f);
                sampleWeights[idx] = MathF.Min(MathF.Exp(exponent), MaxAwrExpClip);
            }
            else
            {
                // Behavioral cloning: learn from positive/demonstrated actions
                sampleWeights[idx] = outcome >= 0.0 ? 1.0f : 0.1f;
            }
        }

        var gradW = new float[weights.Length];
        var gradB = new float[biases.Length];
        var bestW = (float[])weights.Clone();
        var bestB = (float[])biases.Clone();
        var bestSelLoss = double.PositiveInfinity;
        var staleEpochs = 0;

        var z = new float[rank];
        var dZ = new float[rank];
        var logits = new double[actionCount];
        var probs = new double[actionCount];
        var epochs = Math.Clamp(maxEpochs, 10, 120);
        const float l2 = 1e-3f;

        for (var epoch = 0; epoch < epochs; epoch++)
        {
            var lr = 0.18f * (0.5f * (1f + MathF.Cos(MathF.PI * epoch / epochs))) + 0.015f;
            Array.Clear(gradW);
            Array.Clear(gradB);
            var totalWeight = 0.0;

            foreach (var idx in trainIdx)
            {
                var c = cases[idx];
                var target = actionToIndex[c.Action];
                var sw = sampleWeights[idx];
                totalWeight += sw;
                var x = c.Features;

                for (var r = 0; r < rank; r++)
                {
                    z[r] = SimdOutcomeSlab.Dot(x, weights.AsSpan(uLen + (r * dims), dims));
                }

                for (var a = 0; a < actionCount; a++)
                {
                    logits[a] = SimdOutcomeSlab.Dot(weights.AsSpan(a * rank, rank), z) + biases[a];
                }

                Softmax(logits, 1.0, probs);

                Array.Clear(dZ);
                for (var a = 0; a < actionCount; a++)
                {
                    var err = (float)((probs[a] - (a == target ? 1.0 : 0.0)) * sw);
                    gradB[a] += err;
                    var uOff = a * rank;
                    for (var r = 0; r < rank; r++)
                    {
                        gradW[uOff + r] += err * z[r];
                        dZ[r] += err * weights[uOff + r];
                    }
                }

                for (var r = 0; r < rank; r++)
                {
                    var dzr = dZ[r];
                    if (MathF.Abs(dzr) <= 1e-9f)
                    {
                        continue;
                    }

                    var vOff = uLen + (r * dims);
                    for (var d = 0; d < dims; d++)
                    {
                        gradW[vOff + d] += dzr * x[d];
                    }
                }
            }

            var invW = (float)(1.0 / Math.Max(1.0, totalWeight));
            for (var a = 0; a < actionCount; a++)
            {
                biases[a] -= lr * (gradB[a] * invW);
            }

            for (var i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                weights[i] = w - (lr * ((gradW[i] * invW) + (l2 * w)));
            }

            var selLoss = ComputeBilinearNll(cases, selectionIdx, actionToIndex, actionCount, dims, weights, biases);
            if (selLoss < bestSelLoss - 1e-5)
            {
                bestSelLoss = selLoss;
                Array.Copy(weights, bestW, weights.Length);
                Array.Copy(biases, bestB, biases.Length);
                staleEpochs = 0;
            }
            else if (++staleEpochs >= 8)
            {
                break;
            }
        }

        return (bestW, bestB);
    }

    private static float CalibrateTemperatureOnSelection(
        HeadKind kind,
        int dims,
        int actionCount,
        float[] weights,
        float[] biases,
        IReadOnlyList<DecisionTrainingCase> cases,
        int[] selectionIdx,
        Dictionary<string, int> actionToIndex)
    {
        if (selectionIdx.Length == 0 || actionCount <= 1)
        {
            return 1.0f;
        }

        var logitsPerCase = ComputeLogitsMatrix(kind, dims, actionCount, weights, biases, cases, selectionIdx);
        var targets = selectionIdx.Select(idx => actionToIndex[cases[idx].Action]).ToArray();

        // Coarse log-grid search + golden-section refinement over T in [0.05, 5.0]
        var bestTemp = 1.0f;
        var bestLoss = double.PositiveInfinity;

        for (var step = 0; step <= 40; step++)
        {
            var t = 0.05f * MathF.Pow(100f, step / 40f);
            var loss = CalibrationObjective(logitsPerCase, targets, t);
            if (loss < bestLoss)
            {
                bestLoss = loss;
                bestTemp = t;
            }
        }

        var lo = Math.Max(0.05f, bestTemp * 0.7f);
        var hi = Math.Min(5.0f, bestTemp * 1.4f);
        const float phi = 0.61803398875f;
        for (var iter = 0; iter < 16; iter++)
        {
            var m1 = hi - (phi * (hi - lo));
            var m2 = lo + (phi * (hi - lo));
            if (CalibrationObjective(logitsPerCase, targets, m1) < CalibrationObjective(logitsPerCase, targets, m2))
            {
                hi = m2;
            }
            else
            {
                lo = m1;
            }
        }

        return Math.Clamp((lo + hi) * 0.5f, 0.05f, 5.0f);
    }

    private static (double ReportEce, bool IsCalibrated) EvaluateReportCalibration(
        HeadKind kind,
        int dims,
        int actionCount,
        float[] weights,
        float[] biases,
        float temperature,
        IReadOnlyList<DecisionTrainingCase> cases,
        int[] reportIdx,
        Dictionary<string, int> actionToIndex)
    {
        if (reportIdx.Length == 0)
        {
            return (0.0, false);
        }

        var logitsPerCase = ComputeLogitsMatrix(kind, dims, actionCount, weights, biases, cases, reportIdx);
        var confidences = new double[reportIdx.Length];
        var correctness = new bool[reportIdx.Length];
        var probs = new double[actionCount];

        for (var i = 0; i < reportIdx.Length; i++)
        {
            Softmax(logitsPerCase[i], temperature, probs);
            var bestAction = 0;
            var bestProb = probs[0];
            for (var a = 1; a < actionCount; a++)
            {
                if (probs[a] > bestProb)
                {
                    bestProb = probs[a];
                    bestAction = a;
                }
            }

            confidences[i] = bestProb;
            correctness[i] = bestAction == actionToIndex[cases[reportIdx[i]].Action];
        }

        var reportEce = ComputeExpectedCalibrationError(confidences, correctness, numBins: 10);
        if (reportIdx.Length < 10)
        {
            return (reportEce, false);
        }

        // Deterministic report-slice bootstrap bound (200 resamples, 95th percentile upper bound)
        var rng = new Random(0x56454E4E);
        const int bootstrapSamples = 200;
        var bootEces = new double[bootstrapSamples];
        var sampleConf = new double[reportIdx.Length];
        var sampleCorr = new bool[reportIdx.Length];
        for (var b = 0; b < bootstrapSamples; b++)
        {
            for (var i = 0; i < reportIdx.Length; i++)
            {
                var pick = rng.Next(reportIdx.Length);
                sampleConf[i] = confidences[pick];
                sampleCorr[i] = correctness[pick];
            }

            bootEces[b] = ComputeExpectedCalibrationError(sampleConf, sampleCorr, numBins: 10);
        }

        Array.Sort(bootEces);
        var p95 = bootEces[(int)Math.Floor(0.95 * (bootstrapSamples - 1))];
        var calibrated = reportEce <= MaxCalibratedEce && p95 <= MaxCalibratedEce * 1.65;
        return (reportEce, calibrated);
    }

    private static double[][] ComputeLogitsMatrix(
        HeadKind kind,
        int dims,
        int actionCount,
        float[] weights,
        float[] biases,
        IReadOnlyList<DecisionTrainingCase> cases,
        int[] indices)
    {
        var matrix = new double[indices.Length][];
        Span<float> z = stackalloc float[CompiledDecisionHead.BilinearRank];
        var uLen = actionCount * CompiledDecisionHead.BilinearRank;

        for (var row = 0; row < indices.Length; row++)
        {
            var x = cases[indices[row]].Features;
            var logits = new double[actionCount];

            if (kind == HeadKind.CosineAbstention)
            {
                var normX = x.ToArray();
                SimdOutcomeSlab.NormalizeInPlace(normX);
                for (var a = 0; a < actionCount; a++)
                {
                    logits[a] = SimdOutcomeSlab.Dot(normX, weights.AsSpan(a * dims, dims));
                }
            }
            else if (kind == HeadKind.LinearChoice)
            {
                for (var a = 0; a < actionCount; a++)
                {
                    logits[a] = SimdOutcomeSlab.Dot(x, weights.AsSpan(a * dims, dims)) + biases[a];
                }
            }
            else
            {
                for (var r = 0; r < CompiledDecisionHead.BilinearRank; r++)
                {
                    z[r] = SimdOutcomeSlab.Dot(x, weights.AsSpan(uLen + (r * dims), dims));
                }

                for (var a = 0; a < actionCount; a++)
                {
                    logits[a] = SimdOutcomeSlab.Dot(weights.AsSpan(a * CompiledDecisionHead.BilinearRank, CompiledDecisionHead.BilinearRank), z) + biases[a];
                }
            }

            matrix[row] = logits;
        }

        return matrix;
    }

    private static double CalibrationObjective(double[][] logitsMatrix, int[] targets, float temperature)
    {
        var nll = 0.0;
        var aCount = logitsMatrix[0].Length;
        var probs = new double[aCount];
        var confs = new double[logitsMatrix.Length];
        var corrs = new bool[logitsMatrix.Length];

        for (var i = 0; i < logitsMatrix.Length; i++)
        {
            Softmax(logitsMatrix[i], temperature, probs);
            var target = targets[i];
            nll -= Math.Log(Math.Max(1e-9, probs[target]));

            var bestIdx = 0;
            var bestProb = probs[0];
            for (var a = 1; a < aCount; a++)
            {
                if (probs[a] > bestProb)
                {
                    bestProb = probs[a];
                    bestIdx = a;
                }
            }

            confs[i] = bestProb;
            corrs[i] = bestIdx == target;
        }

        var avgNll = nll / logitsMatrix.Length;
        var ece = ComputeExpectedCalibrationError(confs, corrs, numBins: 10);
        return avgNll + (0.25 * ece);
    }

    private static double ComputeLinearNll(
        IReadOnlyList<DecisionTrainingCase> cases,
        int[] indices,
        Dictionary<string, int> actionToIndex,
        int actionCount,
        int dims,
        float[] weights,
        float[] biases)
    {
        var logits = new double[actionCount];
        var probs = new double[actionCount];
        var loss = 0.0;

        foreach (var idx in indices)
        {
            var c = cases[idx];
            var target = actionToIndex[c.Action];
            for (var a = 0; a < actionCount; a++)
            {
                logits[a] = SimdOutcomeSlab.Dot(c.Features, weights.AsSpan(a * dims, dims)) + biases[a];
            }

            Softmax(logits, 1.0, probs);
            loss -= Math.Log(Math.Max(1e-9, probs[target]));
        }

        return loss / Math.Max(1, indices.Length);
    }

    private static double ComputeBilinearNll(
        IReadOnlyList<DecisionTrainingCase> cases,
        int[] indices,
        Dictionary<string, int> actionToIndex,
        int actionCount,
        int dims,
        float[] weights,
        float[] biases)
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
            var target = actionToIndex[c.Action];
            for (var r = 0; r < rank; r++)
            {
                z[r] = SimdOutcomeSlab.Dot(c.Features, weights.AsSpan(uLen + (r * dims), dims));
            }

            for (var a = 0; a < actionCount; a++)
            {
                logits[a] = SimdOutcomeSlab.Dot(weights.AsSpan(a * rank, rank), z) + biases[a];
            }

            Softmax(logits, 1.0, probs);
            loss -= Math.Log(Math.Max(1e-9, probs[target]));
        }

        return loss / Math.Max(1, indices.Length);
    }

    private static void Softmax(double[] logits, double temperature, double[] destination)
    {
        var t = Math.Max(0.05, temperature);
        var max = logits[0];
        for (var i = 1; i < logits.Length; i++)
        {
            if (logits[i] > max)
            {
                max = logits[i];
            }
        }

        var sum = 0.0;
        for (var i = 0; i < logits.Length; i++)
        {
            var e = Math.Exp((logits[i] - max) / t);
            destination[i] = e;
            sum += e;
        }

        if (sum > 0.0)
        {
            var inv = 1.0 / sum;
            for (var i = 0; i < logits.Length; i++)
            {
                destination[i] *= inv;
            }
        }
    }

    private static ulong Mix64(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
