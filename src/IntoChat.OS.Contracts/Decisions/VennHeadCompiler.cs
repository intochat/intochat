namespace IntoChat.OS.Contracts.Decisions;

public sealed record DecisionTrainingCase(string Action, float[] Features, double OutcomeScore, VectorTag? Tag = null);

public static class VennHeadCompiler
{
    public const int ChunkSize = 64;
    public const float MaxAwrExpClip = 20f;
    public const double MaxCalibratedEce = 0.08;

    public static CompiledDecisionHead Compile(
        string headId, string domain, HeadKind kind, VectorTag tag, IReadOnlyList<DecisionTrainingCase> cases,
        float abstentionThreshold = 0.55f, float awrTau = 0.25f, int maxEpochs = 60)
    {
        var (actions, actionToIndex) = ValidateAndIndexCases(headId, domain, tag, cases);
        var (trainIdx, selectionIdx, reportIdx) = SplitInsertionChunks(cases.Count);
        var threshold = Math.Clamp(abstentionThreshold, 0.05f, 0.99f);
        var (weights, biases) = FitWeights(kind, cases, trainIdx, selectionIdx, actionToIndex, actions.Length, tag.Dimensions, awrTau, maxEpochs);
        var calibratedTemp = HeadCalibration.CalibrateTemperatureOnSelection(kind, tag.Dimensions, actions.Length, weights, biases, cases, selectionIdx, actionToIndex);
        var (reportEce, isCalibrated) = HeadCalibration.EvaluateReportCalibration(kind, tag.Dimensions, actions.Length, weights, biases, calibratedTemp, cases, reportIdx, actionToIndex);
        var sha = CompiledDecisionHead.ComputeWeightsSha256(kind, tag, actions, weights, biases, calibratedTemp, threshold);
        return new CompiledDecisionHead(headId, domain, kind, tag, actions, weights, biases, calibratedTemp, threshold, reportEce, isCalibrated, sha);
    }

    private static (string[] Actions, Dictionary<string, int> Index) ValidateAndIndexCases(
        string headId, string domain, VectorTag tag, IReadOnlyList<DecisionTrainingCase> cases)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(headId);
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(cases);
        if (cases.Count == 0) { throw new ArgumentException("At least one training case is required to compile a decision head.", nameof(cases)); }
        foreach (var c in cases)
        {
            if (c.Tag is not null) { tag.EnsureCompatible(c.Tag); }
            if (c.Features is null || c.Features.Length != tag.Dimensions)
            {
                throw new ArgumentException($"Training case for action '{c.Action}' has dimension {c.Features?.Length ?? 0}, expected {tag.Dimensions}.", nameof(cases));
            }
        }
        var actions = cases.Select(static c => c.Action).Where(static a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.Ordinal).OrderBy(static a => a, StringComparer.Ordinal).ToArray();
        if (actions.Length == 0) { throw new ArgumentException("Training cases must declare at least one non-empty action.", nameof(cases)); }
        var map = new Dictionary<string, int>(actions.Length, StringComparer.Ordinal);
        for (var i = 0; i < actions.Length; i++) { map[actions[i]] = i; }
        return (actions, map);
    }

    private static (float[] Weights, float[] Biases) FitWeights(
        HeadKind kind, IReadOnlyList<DecisionTrainingCase> cases, int[] trainIdx, int[] selectionIdx,
        Dictionary<string, int> actionToIndex, int actionCount, int dims, float awrTau, int maxEpochs)
        => kind switch
        {
            HeadKind.CosineAbstention => HeadTrainers.FitCosinePrototypes(cases, trainIdx, actionToIndex, actionCount, dims),
            HeadKind.LinearChoice => HeadTrainers.FitLinearChoice(cases, trainIdx, selectionIdx, actionToIndex, actionCount, dims, maxEpochs),
            _ => HeadTrainers.FitRank16Bilinear(cases, trainIdx, selectionIdx, actionToIndex, actionCount, dims, kind == HeadKind.Rank16BilinearAwr, Math.Max(0.05f, awrTau), maxEpochs),
        };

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
            if (counts[b] > 0) { ece += (counts[b] / (double)confidences.Count) * Math.Abs((accSum[b] / counts[b]) - (confSum[b] / counts[b])); }
        }
        return ece;
    }
}
