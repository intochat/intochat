namespace DigitalBrain.Engine;

public sealed record LearningOptions
{
    public float Rate { get; init; } = 0.08f;
    public float HopDecay { get; init; } = 0.7f;
    public float RowExcitatoryBudget { get; init; } = 3.0f;
    public float PassiveDecayRate { get; init; } = 0.01f;
    public float ShortcutThreshold { get; init; } = 0.15f;
    public int MaxRetainedCauses { get; init; } = 4096;

    public void Validate()
    {
        if (!float.IsFinite(Rate) || Rate <= 0f || Rate > 1f) { throw new ArgumentOutOfRangeException(nameof(Rate)); }
        if (!float.IsFinite(HopDecay) || HopDecay <= 0f || HopDecay > 1f) { throw new ArgumentOutOfRangeException(nameof(HopDecay)); }
        if (!float.IsFinite(RowExcitatoryBudget) || RowExcitatoryBudget <= 0f) { throw new ArgumentOutOfRangeException(nameof(RowExcitatoryBudget)); }
        if (!float.IsFinite(PassiveDecayRate) || PassiveDecayRate < 0f || PassiveDecayRate >= 1f) { throw new ArgumentOutOfRangeException(nameof(PassiveDecayRate)); }
        if (!float.IsFinite(ShortcutThreshold) || ShortcutThreshold <= 0f || ShortcutThreshold > 1f) { throw new ArgumentOutOfRangeException(nameof(ShortcutThreshold)); }
        if (MaxRetainedCauses <= 0) { throw new ArgumentOutOfRangeException(nameof(MaxRetainedCauses)); }
    }
}

public sealed record BrainOptions
{
    private readonly Dictionary<NeuronId, float> _neuronThresholds = [];

    public float DefaultThreshold { get; init; } = 0.25f;
    public int MaxHops { get; init; } = 6;
    public int MaxFrontier { get; init; } = 12;
    public LearningOptions Learning { get; init; } = new();
    public IReadOnlyDictionary<NeuronId, float> NeuronThresholds => _neuronThresholds;

    public BrainOptions WithNeuronThreshold(NeuronId id, float threshold)
    {
        if (id.IsEmpty) { throw new ArgumentException("NeuronId cannot be empty.", nameof(id)); }
        if (!float.IsFinite(threshold) || threshold < 0f || threshold > 1f) { throw new ArgumentOutOfRangeException(nameof(threshold)); }
        _neuronThresholds[id] = threshold;
        return this;
    }

    public float GetThreshold(NeuronId id)
        => _neuronThresholds.TryGetValue(id, out var threshold) ? threshold : DefaultThreshold;

    public void Validate()
    {
        if (!float.IsFinite(DefaultThreshold) || DefaultThreshold < 0f || DefaultThreshold > 1f) { throw new ArgumentOutOfRangeException(nameof(DefaultThreshold)); }
        if (MaxHops <= 0 || MaxHops > 64) { throw new ArgumentOutOfRangeException(nameof(MaxHops)); }
        if (MaxFrontier <= 0 || MaxFrontier > 1024) { throw new ArgumentOutOfRangeException(nameof(MaxFrontier)); }
        Learning.Validate();
    }
}
