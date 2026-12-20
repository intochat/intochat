using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Contracts.Decisions;

public enum HeadKind
{
    LinearChoice = 0,
    CosineAbstention = 1,
    Rank16BilinearAwr = 2,
    Rank16BilinearBc = 3,
}

public sealed record HeadEvaluationResult(
    bool Abstained,
    string? ChosenAction,
    double Confidence,
    double RawTopScore,
    double[] ActionProbabilities);

public sealed record CompiledDecisionHead(
    string HeadId,
    string Domain,
    HeadKind Kind,
    VectorTag Tag,
    string[] Actions,
    float[] Weights,
    float[] Biases,
    float Temperature,
    float AbstentionThreshold,
    double ReportEce,
    bool IsCalibrated,
    string WeightsSha256)
{
    public const int BilinearRank = 16;

    public HeadEvaluationResult Evaluate(ReadOnlySpan<float> features, VectorTag? featureTag = null, string[]? candidateActions = null)
    {
        if (featureTag is not null) { Tag.EnsureCompatible(featureTag); }
        if (features.Length != Tag.Dimensions)
        {
            throw new ArgumentException($"Feature dimension mismatch: head '{HeadId}' requires {Tag.Dimensions}, got {features.Length}.", nameof(features));
        }
        if (Actions.Length == 0) { return new HeadEvaluationResult(true, null, 0.0, 0.0, []); }
        var (logits, rawScores) = ScoreActions(features);
        var allowed = candidateActions is { Length: > 0 } ? new HashSet<string>(candidateActions, StringComparer.Ordinal) : null;
        return SelectOutcome(logits, rawScores, allowed);
    }

    private (double[] Logits, double[] RawScores) ScoreActions(ReadOnlySpan<float> features)
    {
        var d = Tag.Dimensions;
        var aCount = Actions.Length;
        var logits = new double[aCount];
        var rawScores = new double[aCount];
        if (Kind == HeadKind.CosineAbstention)
        {
            var normQuery = features.ToArray();
            VectorKernels.NormalizeInPlace(normQuery);
            for (var a = 0; a < aCount; a++) { logits[a] = rawScores[a] = VectorKernels.Dot(normQuery, Weights.AsSpan(a * d, d)); }
        }
        else if (Kind == HeadKind.LinearChoice)
        {
            for (var a = 0; a < aCount; a++) { logits[a] = rawScores[a] = VectorKernels.Dot(features, Weights.AsSpan(a * d, d)) + (a < Biases.Length ? Biases[a] : 0f); }
        }
        else
        {
            ScoreBilinear(features, d, aCount, logits, rawScores);
        }
        return (logits, rawScores);
    }

    private void ScoreBilinear(ReadOnlySpan<float> features, int d, int aCount, double[] logits, double[] rawScores)
    {
        var uLen = aCount * BilinearRank;
        Span<float> projected = stackalloc float[BilinearRank];
        for (var r = 0; r < BilinearRank; r++) { projected[r] = VectorKernels.Dot(features, Weights.AsSpan(uLen + (r * d), d)); }
        for (var a = 0; a < aCount; a++)
        {
            logits[a] = rawScores[a] = VectorKernels.Dot(Weights.AsSpan(a * BilinearRank, BilinearRank), projected) + (a < Biases.Length ? Biases[a] : 0f);
        }
    }

    private HeadEvaluationResult SelectOutcome(double[] logits, double[] rawScores, HashSet<string>? allowed)
    {
        var aCount = Actions.Length;
        var maxLogit = double.NegativeInfinity;
        for (var a = 0; a < aCount; a++)
        {
            if ((allowed is null || allowed.Contains(Actions[a])) && logits[a] > maxLogit) { maxLogit = logits[a]; }
        }
        if (double.IsNegativeInfinity(maxLogit)) { return new HeadEvaluationResult(true, null, 0.0, 0.0, new double[aCount]); }
        var probs = ComputeProbabilities(logits, maxLogit, allowed);
        var (bestIdx, bestProb, bestRaw) = FindBestAction(probs, rawScores, allowed);
        if (bestIdx < 0) { return new HeadEvaluationResult(true, null, 0.0, 0.0, probs); }
        if (Kind == HeadKind.CosineAbstention)
        {
            var eff = Math.Max(0.0, bestRaw);
            var abstain = eff < AbstentionThreshold;
            return new HeadEvaluationResult(abstain, abstain ? null : Actions[bestIdx], abstain ? eff : Math.Max(bestProb, eff), bestRaw, probs);
        }
        var shouldAbstain = bestProb < AbstentionThreshold;
        return new HeadEvaluationResult(shouldAbstain, shouldAbstain ? null : Actions[bestIdx], bestProb, bestRaw, probs);
    }

    private double[] ComputeProbabilities(double[] logits, double maxLogit, HashSet<string>? allowed)
    {
        var probs = new double[Actions.Length];
        var temp = Math.Max(0.05f, Temperature);
        var sumExp = 0.0;
        for (var a = 0; a < Actions.Length; a++)
        {
            if (allowed is not null && !allowed.Contains(Actions[a])) { continue; }
            var e = Math.Exp((logits[a] - maxLogit) / temp);
            probs[a] = e;
            sumExp += e;
        }
        if (sumExp > 0.0) { for (var a = 0; a < probs.Length; a++) { probs[a] /= sumExp; } }
        return probs;
    }

    private (int BestIdx, double BestProb, double BestRaw) FindBestAction(double[] probs, double[] rawScores, HashSet<string>? allowed)
    {
        var bestIdx = -1;
        var bestProb = 0.0;
        var bestRaw = double.NegativeInfinity;
        for (var a = 0; a < Actions.Length; a++)
        {
            if (allowed is not null && !allowed.Contains(Actions[a])) { continue; }
            if (probs[a] > bestProb || (Math.Abs(probs[a] - bestProb) <= 1e-12 && rawScores[a] > bestRaw))
            {
                bestProb = probs[a];
                bestRaw = rawScores[a];
                bestIdx = a;
            }
        }
        return (bestIdx, bestProb, bestRaw);
    }

    public static string ComputeWeightsSha256(
        HeadKind kind, VectorTag tag, IReadOnlyList<string> actions, ReadOnlySpan<float> weights,
        ReadOnlySpan<float> biases, float temperature, float abstentionThreshold)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendInt(hasher, (int)kind);
        AppendInt(hasher, tag.ReaderRevision);
        AppendInt(hasher, tag.Dimensions);
        AppendLengthPrefixedUtf8(hasher, tag.Encoder);
        AppendLengthPrefixedUtf8(hasher, tag.Representation);
        AppendInt(hasher, actions.Count);
        for (var i = 0; i < actions.Count; i++) { AppendLengthPrefixedUtf8(hasher, actions[i]); }
        AppendFloatArray(hasher, weights);
        AppendFloatArray(hasher, biases);
        AppendSingle(hasher, temperature);
        AppendSingle(hasher, abstentionThreshold);
        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }

    private static void AppendInt(IncrementalHash hasher, int value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buf, value);
        hasher.AppendData(buf);
    }

    private static void AppendSingle(IncrementalHash hasher, float value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(buf, value);
        hasher.AppendData(buf);
    }

    private static void AppendFloatArray(IncrementalHash hasher, ReadOnlySpan<float> values)
    {
        AppendInt(hasher, values.Length);
        for (var i = 0; i < values.Length; i++) { AppendSingle(hasher, values[i]); }
    }

    private static void AppendLengthPrefixedUtf8(IncrementalHash hasher, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
        AppendInt(hasher, bytes.Length);
        hasher.AppendData(bytes);
    }
}
