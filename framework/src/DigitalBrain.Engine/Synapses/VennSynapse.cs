using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Engine.Thinking;

namespace DigitalBrain.Engine.Synapses;

public enum VennHeadKind
{
    CosineAbstention = 0,
    LinearChoice = 1,
    Rank16BilinearAwr = 2,
    Rank16BilinearBc = 3,
}

public sealed record VennTrainingCase(NeuronTarget Target, float[] Vector384, float OutcomeScore);

public readonly record struct VennDecision(
    bool Abstained,
    NeuronTarget BestTarget,
    float Confidence,
    float Entropy);

public sealed record VennSynapse(
    SynapseId Id,
    NeuronTarget Source,
    NeuronTarget Target,
    VennHeadKind Kind,
    NeuronTarget[] Branches,
    float[] Weights,
    float[] Biases,
    float Temperature,
    float AbstentionThreshold,
    double ReportEce,
    bool IsCalibrated,
    string WeightsSha256) : ISynapse
{
    public const int Dimensions = ProcrustesLandmarks.CanonicalDimensions;
    public const int BilinearRank = 16;

    public VennDecision Evaluate(ReadOnlySpan<float> vector384)
    {
        if (vector384.Length != Dimensions)
        {
            throw new ArgumentException($"Expected {Dimensions}-D vector, got {vector384.Length}.", nameof(vector384));
        }
        if (Branches.Length == 0) { return new VennDecision(true, default, 0f, 0f); }
        var (logits, rawScores) = ScoreBranches(vector384);
        var probs = ComputeProbabilities(logits);
        var (bestIdx, bestProb, bestRaw) = FindBestBranch(probs, rawScores);
        if (bestIdx < 0) { return new VennDecision(true, default, 0f, 0f); }
        var entropy = ComputeEntropy(probs);
        if (Kind == VennHeadKind.CosineAbstention)
        {
            var eff = Math.Max(0.0, bestRaw);
            var abstain = eff < AbstentionThreshold;
            var conf = (float)(abstain ? eff : Math.Max(bestProb, eff));
            return new VennDecision(abstain, abstain ? default : Branches[bestIdx], conf, entropy);
        }
        var shouldAbstain = bestProb < AbstentionThreshold;
        return new VennDecision(shouldAbstain, shouldAbstain ? default : Branches[bestIdx], (float)bestProb, entropy);
    }

    private (double[] Logits, double[] RawScores) ScoreBranches(ReadOnlySpan<float> vector384)
    {
        var bCount = Branches.Length;
        var logits = new double[bCount];
        var rawScores = new double[bCount];
        if (Kind == VennHeadKind.CosineAbstention)
        {
            var norm = vector384.ToArray();
            VectorMath.NormalizeInPlace(norm);
            for (var b = 0; b < bCount; b++) { logits[b] = rawScores[b] = VectorMath.Dot(norm, Weights.AsSpan(b * Dimensions, Dimensions)); }
            return (logits, rawScores);
        }
        if (Kind == VennHeadKind.LinearChoice)
        {
            for (var b = 0; b < bCount; b++) { logits[b] = rawScores[b] = VectorMath.Dot(vector384, Weights.AsSpan(b * Dimensions, Dimensions)) + (b < Biases.Length ? Biases[b] : 0f); }
            return (logits, rawScores);
        }
        ScoreBilinear(vector384, bCount, logits, rawScores);
        return (logits, rawScores);
    }

    private void ScoreBilinear(ReadOnlySpan<float> vector384, int bCount, double[] logits, double[] rawScores)
    {
        var uLen = bCount * BilinearRank;
        Span<float> projected = stackalloc float[BilinearRank];
        for (var r = 0; r < BilinearRank; r++) { projected[r] = VectorMath.Dot(vector384, Weights.AsSpan(uLen + (r * Dimensions), Dimensions)); }
        for (var b = 0; b < bCount; b++)
        {
            logits[b] = rawScores[b] = VectorMath.Dot(Weights.AsSpan(b * BilinearRank, BilinearRank), projected) + (b < Biases.Length ? Biases[b] : 0f);
        }
    }

    private double[] ComputeProbabilities(double[] logits)
    {
        var probs = new double[logits.Length];
        VennHeadCalibration.Softmax(logits, Math.Max(0.05f, Temperature), probs);
        return probs;
    }

    private static (int BestIdx, double BestProb, double BestRaw) FindBestBranch(double[] probs, double[] rawScores)
    {
        var bestIdx = -1;
        var bestProb = -1.0;
        var bestRaw = double.NegativeInfinity;
        for (var b = 0; b < probs.Length; b++)
        {
            if (probs[b] > bestProb || (Math.Abs(probs[b] - bestProb) <= 1e-12 && rawScores[b] > bestRaw))
            {
                bestProb = probs[b];
                bestRaw = rawScores[b];
                bestIdx = b;
            }
        }
        return (bestIdx, bestProb, bestRaw);
    }

    private static float ComputeEntropy(double[] probs)
    {
        var entropy = 0.0;
        for (var i = 0; i < probs.Length; i++)
        {
            if (probs[i] > 1e-12) { entropy -= probs[i] * Math.Log(probs[i]); }
        }
        return (float)entropy;
    }

    public static string ComputeWeightsSha256(
        VennHeadKind kind, IReadOnlyList<NeuronTarget> branches, ReadOnlySpan<float> weights,
        ReadOnlySpan<float> biases, float temperature, float abstentionThreshold)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendInt(hasher, (int)kind);
        AppendInt(hasher, Dimensions);
        AppendInt(hasher, branches.Count);
        for (var i = 0; i < branches.Count; i++)
        {
            AppendUtf8(hasher, branches[i].Type ?? string.Empty);
            AppendUtf8(hasher, branches[i].Key ?? string.Empty);
        }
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

    private static void AppendUtf8(IncrementalHash hasher, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        AppendInt(hasher, bytes.Length);
        hasher.AppendData(bytes);
    }
}
