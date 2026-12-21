using System.Numerics.Tensors;
using System.Text.Json.Serialization;
using DigitalBrain.Vectors;

namespace DigitalBrain.Decisions;

public readonly record struct VennAbersInterval(float Lower, float Upper)
{
    public float Width => MathF.Max(0f, Upper - Lower);

    public float Mean => 0.5f * (Lower + Upper);
}

public sealed record DecisionEvaluation(
    bool Abstained,
    string? ChosenAction,
    VennAbersInterval Interval,
    float RawTopScore);

public sealed record CalibratedDecisionHead
{
    [JsonConstructor]
    public CalibratedDecisionHead(
        string headId,
        VectorSpaceId space,
        int dimensions,
        string[] actions,
        float[] weights,
        float[] biases,
        float temperature = 1.0f,
        float abstentionThreshold = 0.55f,
        float maxIntervalWidth = 0.30f,
        float calibrationMargin = 0.05f)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(headId);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(dimensions, 0);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(biases);
        if (actions.Length == 0) { throw new ArgumentException("CalibratedDecisionHead requires at least one action.", nameof(actions)); }
        if (weights.Length != actions.Length * dimensions)
        {
            throw new ArgumentException("Weights length must equal actions.Length * dimensions.", nameof(weights));
        }

        HeadId = headId;
        Space = space;
        Dimensions = dimensions;
        Actions = actions;
        Weights = weights;
        Biases = biases;
        Temperature = Math.Clamp(float.IsFinite(temperature) ? temperature : 1.0f, 0.05f, 10f);
        AbstentionThreshold = Math.Clamp(float.IsFinite(abstentionThreshold) ? abstentionThreshold : 0.55f, 0f, 1f);
        MaxIntervalWidth = Math.Clamp(float.IsFinite(maxIntervalWidth) ? maxIntervalWidth : 0.30f, 0.01f, 1f);
        CalibrationMargin = Math.Clamp(float.IsFinite(calibrationMargin) ? calibrationMargin : 0.05f, 0f, 0.5f);
    }

    public string HeadId { get; }
    public VectorSpaceId Space { get; }
    public int Dimensions { get; }
    public string[] Actions { get; }
    public float[] Weights { get; }
    public float[] Biases { get; }
    public float Temperature { get; }
    public float AbstentionThreshold { get; }
    public float MaxIntervalWidth { get; }
    public float CalibrationMargin { get; }

    public DecisionEvaluation Evaluate(EmbeddingVector input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Space != Space || input.Dimensions != Dimensions)
        {
            return new DecisionEvaluation(true, null, new VennAbersInterval(0f, 1f), 0f);
        }

        var logits = ScoreLogits(input.Span);
        var (bestIdx, bestProb, rawTop) = ComputeTopSoftmax(logits);
        var lower = Math.Clamp(bestProb - CalibrationMargin, 0f, 1f);
        var upper = Math.Clamp(bestProb + CalibrationMargin, 0f, 1f);
        var interval = new VennAbersInterval(lower, upper);
        var abstain = interval.Mean < AbstentionThreshold || interval.Width > MaxIntervalWidth;
        return new DecisionEvaluation(abstain, abstain ? null : Actions[bestIdx], interval, rawTop);
    }

    private float[] ScoreLogits(ReadOnlySpan<float> features)
    {
        var logits = new float[Actions.Length];
        for (var a = 0; a < Actions.Length; a++)
        {
            var row = Weights.AsSpan(a * Dimensions, Dimensions);
            var bias = a < Biases.Length ? Biases[a] : 0f;
            logits[a] = TensorPrimitives.Dot(features, row) + bias;
        }

        return logits;
    }

    private (int BestIdx, float BestProb, float RawTop) ComputeTopSoftmax(float[] logits)
    {
        var maxLogit = logits[0];
        var bestIdx = 0;
        for (var i = 1; i < logits.Length; i++)
        {
            if (logits[i] > maxLogit) { maxLogit = logits[i]; bestIdx = i; }
        }

        var sumExp = 0.0;
        var bestExp = 0.0;
        for (var i = 0; i < logits.Length; i++)
        {
            var e = Math.Exp((logits[i] - maxLogit) / Temperature);
            sumExp += e;
            if (i == bestIdx) { bestExp = e; }
        }

        var bestProb = sumExp > 0.0 ? (float)(bestExp / sumExp) : 0f;
        return (bestIdx, bestProb, maxLogit);
    }
}
