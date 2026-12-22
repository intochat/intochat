using System.Collections.Immutable;

namespace DigitalBrain.Engine;

public sealed record BrainOptions
{
    public float DefaultThreshold { get; init; } = 0.25f;
    public int MaxHops { get; init; } = 6;
    public int MaxFrontier { get; init; } = 12;
    public LearningOptions Learning { get; init; } = new();
    public ImmutableDictionary<NeuronId, float> NeuronThresholds { get; init; } = [];

    public BrainOptions WithNeuronThreshold(NeuronId id, float threshold)
    {
        if (id.IsEmpty) { throw new ArgumentException("NeuronId cannot be empty.", nameof(id)); }
        if (!float.IsFinite(threshold) || threshold < 0f || threshold > 1f) { throw new ArgumentOutOfRangeException(nameof(threshold)); }
        return this with { NeuronThresholds = NeuronThresholds.SetItem(id, threshold) };
    }

    public float GetThreshold(NeuronId id)
        => NeuronThresholds.TryGetValue(id, out var threshold) ? threshold : DefaultThreshold;

    public void Validate()
    {
        if (!float.IsFinite(DefaultThreshold) || DefaultThreshold < 0f || DefaultThreshold > 1f) { throw new ArgumentOutOfRangeException(nameof(DefaultThreshold)); }
        if (MaxHops <= 0 || MaxHops > 64) { throw new ArgumentOutOfRangeException(nameof(MaxHops)); }
        if (MaxFrontier <= 0 || MaxFrontier > 1024) { throw new ArgumentOutOfRangeException(nameof(MaxFrontier)); }
        foreach (var (id, threshold) in NeuronThresholds)
        {
            if (id.IsEmpty) { throw new ArgumentException("NeuronId cannot be empty.", nameof(NeuronThresholds)); }
            if (!float.IsFinite(threshold) || threshold < 0f || threshold > 1f) { throw new ArgumentOutOfRangeException(nameof(NeuronThresholds)); }
        }

        Learning.Validate();
    }
}
