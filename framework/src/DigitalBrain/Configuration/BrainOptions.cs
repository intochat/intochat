using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Configuration;

public enum StreamBackpressureMode
{
    DropOldest = 0,
    DropNewest = 1,
}

public sealed class BrainOptions
{
    public const string SectionName = "DigitalBrain";

    [Required]
    [ValidateObjectMembers]
    public BrainPropagationOptions Propagation { get; set; } = new();

    [Required]
    [ValidateObjectMembers]
    public BrainPlasticityOptions Plasticity { get; set; } = new();

    [Required]
    [ValidateObjectMembers]
    public BrainStreamOptions Streams { get; set; } = new();

    public BrainOptions Clone()
        => new()
        {
            Propagation = new BrainPropagationOptions
            {
                DefaultActivationThreshold = Propagation.DefaultActivationThreshold,
                DefaultMaxPropagationHops = Propagation.DefaultMaxPropagationHops,
                DefaultMaxFrontierWidth = Propagation.DefaultMaxFrontierWidth,
            },
            Plasticity = new BrainPlasticityOptions
            {
                LearningRate = Plasticity.LearningRate,
                HopDecayFactor = Plasticity.HopDecayFactor,
                MaxRetainedTraces = Plasticity.MaxRetainedTraces,
            },
            Streams = new BrainStreamOptions
            {
                MaxRetainedSignalsPerTopic = Streams.MaxRetainedSignalsPerTopic,
                SubscriberBufferCapacity = Streams.SubscriberBufferCapacity,
                BackpressureMode = Streams.BackpressureMode,
            },
        };

    public void EnsureValid(string? name = null)
    {
        var result = BrainOptionsValidator.Instance.Validate(name, this);
        if (result.Failed)
        {
            throw new OptionsValidationException(name ?? Options.DefaultName, typeof(BrainOptions), result.Failures);
        }
    }
}

public sealed class BrainPropagationOptions
{
    [Range(0.0001, 0.9999)]
    public float DefaultActivationThreshold { get; set; } = 0.25f;

    [Range(1, 256)]
    public int DefaultMaxPropagationHops { get; set; } = 6;

    [Range(1, 4096)]
    public int DefaultMaxFrontierWidth { get; set; } = 12;
}

public sealed class BrainPlasticityOptions
{
    [Range(0.0001, 1.0)]
    public float LearningRate { get; set; } = 0.18f;

    [Range(0.0, 0.9999)]
    public float HopDecayFactor { get; set; } = 0.85f;

    [Range(16, 1_000_000)]
    public int MaxRetainedTraces { get; set; } = 1024;
}

public sealed class BrainStreamOptions
{
    [Range(16, 1_000_000)]
    public int MaxRetainedSignalsPerTopic { get; set; } = 4096;

    [Range(16, 1_000_000)]
    public int SubscriberBufferCapacity { get; set; } = 1024;

    [EnumDataType(typeof(StreamBackpressureMode))]
    public StreamBackpressureMode BackpressureMode { get; set; } = StreamBackpressureMode.DropOldest;
}

[OptionsValidator]
public sealed partial class BrainOptionsValidator : IValidateOptions<BrainOptions>
{
    public static BrainOptionsValidator Instance { get; } = new();
}
