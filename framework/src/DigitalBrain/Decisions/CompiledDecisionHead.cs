using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace DigitalBrain.Decisions;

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

/// <summary>
/// Immutable, deterministic compiled System-1 decision head with explicit <see cref="VectorTag"/> provenance,
/// calibrated softmax <see cref="Temperature"/>, <see cref="AbstentionThreshold"/>, report-slice
/// <see cref="ReportEce"/> calibration flag, and canonical <see cref="WeightsSha256"/> digest.
/// </summary>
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

    public HeadEvaluationResult Evaluate(
        ReadOnlySpan<float> features,
        VectorTag? featureTag = null,
        string[]? candidateActions = null)
    {
        if (featureTag is not null)
        {
            Tag.EnsureCompatible(featureTag);
        }

        if (features.Length != Tag.Dimensions)
        {
            throw new ArgumentException(
                $"Feature dimension mismatch: head '{HeadId}' requires {Tag.Dimensions}, got {features.Length}.",
                nameof(features));
        }

        if (Actions.Length == 0)
        {
            return new HeadEvaluationResult(true, null, 0.0, 0.0, []);
        }

        var d = Tag.Dimensions;
        var aCount = Actions.Length;
        var logits = new double[aCount];
        var rawScores = new double[aCount];

        if (Kind == HeadKind.CosineAbstention)
        {
            var normQuery = features.ToArray();
            SimdOutcomeSlab.NormalizeInPlace(normQuery);
            for (var a = 0; a < aCount; a++)
            {
                var row = Weights.AsSpan(a * d, d);
                var cos = SimdOutcomeSlab.Dot(normQuery, row);
                rawScores[a] = cos;
                logits[a] = cos;
            }
        }
        else if (Kind == HeadKind.LinearChoice)
        {
            for (var a = 0; a < aCount; a++)
            {
                var row = Weights.AsSpan(a * d, d);
                var logit = SimdOutcomeSlab.Dot(features, row) + (a < Biases.Length ? Biases[a] : 0f);
                rawScores[a] = logit;
                logits[a] = logit;
            }
        }
        else
        {
            // Rank-16 Bilinear: Weights = U[A * R] concatenated with V[R * D]
            var uLen = aCount * BilinearRank;
            Span<float> projected = stackalloc float[BilinearRank];
            for (var r = 0; r < BilinearRank; r++)
            {
                var vRow = Weights.AsSpan(uLen + (r * d), d);
                projected[r] = SimdOutcomeSlab.Dot(features, vRow);
            }

            for (var a = 0; a < aCount; a++)
            {
                var uRow = Weights.AsSpan(a * BilinearRank, BilinearRank);
                var logit = SimdOutcomeSlab.Dot(uRow, projected) + (a < Biases.Length ? Biases[a] : 0f);
                rawScores[a] = logit;
                logits[a] = logit;
            }
        }

        HashSet<string>? allowed = candidateActions is { Length: > 0 }
            ? new HashSet<string>(candidateActions, StringComparer.Ordinal)
            : null;

        var temp = Math.Max(0.05f, Temperature);
        var maxLogit = double.NegativeInfinity;
        for (var a = 0; a < aCount; a++)
        {
            if (allowed is not null && !allowed.Contains(Actions[a]))
            {
                continue;
            }

            if (logits[a] > maxLogit)
            {
                maxLogit = logits[a];
            }
        }

        if (double.IsNegativeInfinity(maxLogit))
        {
            return new HeadEvaluationResult(true, null, 0.0, 0.0, new double[aCount]);
        }

        var probs = new double[aCount];
        var sumExp = 0.0;
        for (var a = 0; a < aCount; a++)
        {
            if (allowed is not null && !allowed.Contains(Actions[a]))
            {
                probs[a] = 0.0;
                continue;
            }

            var e = Math.Exp((logits[a] - maxLogit) / temp);
            probs[a] = e;
            sumExp += e;
        }

        var bestIdx = -1;
        var bestProb = 0.0;
        var bestRaw = double.NegativeInfinity;
        if (sumExp > 0.0)
        {
            for (var a = 0; a < aCount; a++)
            {
                probs[a] /= sumExp;
                if (allowed is not null && !allowed.Contains(Actions[a]))
                {
                    continue;
                }

                if (probs[a] > bestProb || (Math.Abs(probs[a] - bestProb) <= 1e-12 && rawScores[a] > bestRaw))
                {
                    bestProb = probs[a];
                    bestRaw = rawScores[a];
                    bestIdx = a;
                }
            }
        }

        if (bestIdx < 0)
        {
            return new HeadEvaluationResult(true, null, 0.0, 0.0, probs);
        }

        if (Kind == HeadKind.CosineAbstention)
        {
            var effectiveScore = Math.Max(0.0, bestRaw);
            var abstained = effectiveScore < AbstentionThreshold;
            return new HeadEvaluationResult(
                abstained,
                abstained ? null : Actions[bestIdx],
                abstained ? effectiveScore : Math.Max(bestProb, effectiveScore),
                bestRaw,
                probs);
        }

        var shouldAbstain = bestProb < AbstentionThreshold;
        return new HeadEvaluationResult(
            shouldAbstain,
            shouldAbstain ? null : Actions[bestIdx],
            bestProb,
            bestRaw,
            probs);
    }

    public static string ComputeWeightsSha256(
        HeadKind kind,
        VectorTag tag,
        IReadOnlyList<string> actions,
        ReadOnlySpan<float> weights,
        ReadOnlySpan<float> biases,
        float temperature,
        float abstentionThreshold)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> buf4 = stackalloc byte[4];

        BinaryPrimitives.WriteInt32LittleEndian(buf4, (int)kind);
        hasher.AppendData(buf4);
        BinaryPrimitives.WriteInt32LittleEndian(buf4, tag.ReaderRevision);
        hasher.AppendData(buf4);
        BinaryPrimitives.WriteInt32LittleEndian(buf4, tag.Dimensions);
        hasher.AppendData(buf4);
        AppendLengthPrefixedUtf8(hasher, tag.Encoder);
        AppendLengthPrefixedUtf8(hasher, tag.Representation);

        BinaryPrimitives.WriteInt32LittleEndian(buf4, actions.Count);
        hasher.AppendData(buf4);
        for (var i = 0; i < actions.Count; i++)
        {
            AppendLengthPrefixedUtf8(hasher, actions[i]);
        }

        BinaryPrimitives.WriteInt32LittleEndian(buf4, weights.Length);
        hasher.AppendData(buf4);
        for (var i = 0; i < weights.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(buf4, weights[i]);
            hasher.AppendData(buf4);
        }

        BinaryPrimitives.WriteInt32LittleEndian(buf4, biases.Length);
        hasher.AppendData(buf4);
        for (var i = 0; i < biases.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(buf4, biases[i]);
            hasher.AppendData(buf4);
        }

        BinaryPrimitives.WriteSingleLittleEndian(buf4, temperature);
        hasher.AppendData(buf4);
        BinaryPrimitives.WriteSingleLittleEndian(buf4, abstentionThreshold);
        hasher.AppendData(buf4);

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }

    private static void AppendLengthPrefixedUtf8(IncrementalHash hasher, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, bytes.Length);
        hasher.AppendData(lenBuf);
        hasher.AppendData(bytes);
    }
}
