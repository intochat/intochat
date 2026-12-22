using System.Collections.Immutable;

namespace DigitalBrain.Engine;

public sealed record LearningOptions
{
    public float Rate { get; init; } = 0.08f;
    public float HopDecay { get; init; } = 0.7f;
    public float RowExcitatoryBudget { get; init; } = 3.0f;
    public bool EnableCausalShortcuts { get; init; }
    public int ShortcutWindow { get; init; } = 3;
    public float ShortcutGain { get; init; } = 4.0f;
    public float ShortcutThreshold { get; init; } = 0.25f;
    public float DetourDecayMultiplier { get; init; } = 1.5f;
    public int MaxRetainedCauses { get; init; } = 4096;

    public void Validate()
    {
        if (!float.IsFinite(Rate) || Rate <= 0f || Rate > 1f) { throw new ArgumentOutOfRangeException(nameof(Rate)); }
        if (!float.IsFinite(HopDecay) || HopDecay <= 0f || HopDecay > 1f) { throw new ArgumentOutOfRangeException(nameof(HopDecay)); }
        if (!float.IsFinite(RowExcitatoryBudget) || RowExcitatoryBudget <= 0f) { throw new ArgumentOutOfRangeException(nameof(RowExcitatoryBudget)); }
        if (ShortcutWindow < 2 || ShortcutWindow > 16) { throw new ArgumentOutOfRangeException(nameof(ShortcutWindow)); }
        if (!float.IsFinite(ShortcutGain) || ShortcutGain <= 0f) { throw new ArgumentOutOfRangeException(nameof(ShortcutGain)); }
        if (!float.IsFinite(ShortcutThreshold) || ShortcutThreshold <= 0f || ShortcutThreshold > 1f) { throw new ArgumentOutOfRangeException(nameof(ShortcutThreshold)); }
        if (!float.IsFinite(DetourDecayMultiplier) || DetourDecayMultiplier < 0f) { throw new ArgumentOutOfRangeException(nameof(DetourDecayMultiplier)); }
        if (MaxRetainedCauses <= 0) { throw new ArgumentOutOfRangeException(nameof(MaxRetainedCauses)); }
    }
}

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
