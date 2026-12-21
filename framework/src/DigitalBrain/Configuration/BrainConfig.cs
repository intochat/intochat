namespace DigitalBrain.Configuration;

public enum StreamBackpressureMode
{
    Wait,
    DropOldest,
    DropNewest,
}

public sealed record BrainConfig(
    float DefaultThreshold = 0.25f,
    int DefaultMaxHops = 6,
    int DefaultMaxFrontier = 12,
    float LearningRate = 0.18f,
    float HopDecay = 0.85f,
    int MaxRetainedTraces = 1024,
    int MaxRetainedSignalsPerTopic = 4096,
    int SubscriberBufferCapacity = 1024,
    StreamBackpressureMode BackpressureMode = StreamBackpressureMode.Wait)
{
    public static BrainConfig Default { get; } = new();

    public void EnsureValid()
    {
        if (!float.IsFinite(DefaultThreshold) || DefaultThreshold <= 0f || DefaultThreshold >= 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(DefaultThreshold), "DefaultThreshold must be in (0, 1).");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(DefaultMaxHops, nameof(DefaultMaxHops));
        ArgumentOutOfRangeException.ThrowIfLessThan(DefaultMaxFrontier, 1, nameof(DefaultMaxFrontier));
        if (!float.IsFinite(LearningRate) || LearningRate <= 0f || LearningRate > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(LearningRate), "LearningRate must be in (0, 1].");
        }

        if (!float.IsFinite(HopDecay) || HopDecay <= 0f || HopDecay > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(HopDecay), "HopDecay must be in (0, 1].");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(MaxRetainedTraces, 1, nameof(MaxRetainedTraces));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxRetainedSignalsPerTopic, 1, nameof(MaxRetainedSignalsPerTopic));
        ArgumentOutOfRangeException.ThrowIfLessThan(SubscriberBufferCapacity, 1, nameof(SubscriberBufferCapacity));
    }
}
