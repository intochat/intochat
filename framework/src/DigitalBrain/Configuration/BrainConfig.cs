namespace DigitalBrain.Configuration;

public enum StreamBackpressureMode
{
    Wait = 0,
    DropOldest = 1,
    DropNewest = 2,
}

public sealed record BrainPropagationConfig(
    float DefaultActivationThreshold = 0.25f,
    int DefaultMaxPropagationHops = 6,
    int DefaultMaxFrontierWidth = 12)
{
    public void EnsureValid()
    {
        if (!float.IsFinite(DefaultActivationThreshold) || DefaultActivationThreshold <= 0f || DefaultActivationThreshold >= 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(DefaultActivationThreshold), "DefaultActivationThreshold must lie in (0, 1).");
        }

        if (DefaultMaxPropagationHops is < 1 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(DefaultMaxPropagationHops), "DefaultMaxPropagationHops must lie in [1, 256].");
        }

        if (DefaultMaxFrontierWidth is < 1 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(DefaultMaxFrontierWidth), "DefaultMaxFrontierWidth must lie in [1, 4096].");
        }
    }
}

public sealed record BrainPlasticityConfig(
    float LearningRate = 0.18f,
    float HopDecayFactor = 0.85f,
    int MaxRetainedTraces = 1024,
    float RowExcitatoryBudget = 0f)
{
    public void EnsureValid()
    {
        if (!float.IsFinite(LearningRate) || LearningRate <= 0f || LearningRate > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(LearningRate), "LearningRate must lie in (0, 1].");
        }

        if (!float.IsFinite(HopDecayFactor) || HopDecayFactor < 0f || HopDecayFactor >= 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(HopDecayFactor), "HopDecayFactor must lie in [0, 1).");
        }

        if (MaxRetainedTraces is < 16 or > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxRetainedTraces), "MaxRetainedTraces must lie in [16, 1000000].");
        }

        if (!float.IsFinite(RowExcitatoryBudget) || RowExcitatoryBudget < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(RowExcitatoryBudget), "RowExcitatoryBudget must be finite and >= 0.");
        }
    }
}

public sealed record BrainStreamConfig(
    int MaxRetainedSignalsPerTopic = 4096,
    int SubscriberBufferCapacity = 1024,
    StreamBackpressureMode BackpressureMode = StreamBackpressureMode.Wait)
{
    public void EnsureValid()
    {
        if (MaxRetainedSignalsPerTopic is < 16 or > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxRetainedSignalsPerTopic), "MaxRetainedSignalsPerTopic must lie in [16, 1000000].");
        }

        if (SubscriberBufferCapacity is < 16 or > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(nameof(SubscriberBufferCapacity), "SubscriberBufferCapacity must lie in [16, 1000000].");
        }

        if (!Enum.IsDefined(BackpressureMode))
        {
            throw new ArgumentOutOfRangeException(nameof(BackpressureMode), "Invalid StreamBackpressureMode.");
        }
    }
}

public sealed record BrainConfig
{
    public static BrainConfig Default { get; } = new();

    public BrainConfig(
        BrainPropagationConfig? propagation = null,
        BrainPlasticityConfig? plasticity = null,
        BrainStreamConfig? streams = null)
    {
        Propagation = propagation ?? new BrainPropagationConfig();
        Plasticity = plasticity ?? new BrainPlasticityConfig();
        Streams = streams ?? new BrainStreamConfig();
    }

    public BrainPropagationConfig Propagation { get; init; }

    public BrainPlasticityConfig Plasticity { get; init; }

    public BrainStreamConfig Streams { get; init; }

    public void EnsureValid()
    {
        ArgumentNullException.ThrowIfNull(Propagation);
        ArgumentNullException.ThrowIfNull(Plasticity);
        ArgumentNullException.ThrowIfNull(Streams);
        Propagation.EnsureValid();
        Plasticity.EnsureValid();
        Streams.EnsureValid();
    }
}
