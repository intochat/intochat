namespace DigitalBrain;

public sealed record LearningOptions
{
    public float Rate { get; init; } = 0.18f;

    public float HopDecay { get; init; } = 0.85f;

    public int MaxRetainedTraces { get; init; } = 1024;

    public LearningOptions Validate()
    {
        if (!float.IsFinite(Rate) || Rate is <= 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(Rate), "Rate must be in (0, 1].");
        }

        if (!float.IsFinite(HopDecay) || HopDecay is <= 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(HopDecay), "HopDecay must be in (0, 1].");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(MaxRetainedTraces, 1);
        return this;
    }
}

public sealed record BrainOptions
{
    public static BrainOptions Default { get; } = new();

    public float DefaultThreshold { get; init; } = 0.25f;

    public int DefaultMaxHops { get; init; } = 6;

    public int DefaultMaxFrontier { get; init; } = 12;

    public LearningOptions Learning { get; init; } = new();

    public BrainOptions Validate()
    {
        if (!float.IsFinite(DefaultThreshold) || DefaultThreshold is <= 0f or >= 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(DefaultThreshold), "DefaultThreshold must be in (0, 1).");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(DefaultMaxHops);
        ArgumentOutOfRangeException.ThrowIfLessThan(DefaultMaxFrontier, 1);
        ArgumentNullException.ThrowIfNull(Learning);
        _ = Learning.Validate();
        return this;
    }
}
