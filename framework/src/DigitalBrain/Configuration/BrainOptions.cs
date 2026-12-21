using System.ComponentModel.DataAnnotations;
using DigitalBrain.Plasticity;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Configuration;

public enum StreamBackpressureMode
{
    DropOldest = 0,
    DropNewest = 1,
    Wait = 2,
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
}

public sealed class BrainPropagationOptions
{
    [Range(0.0001, 0.9999)]
    public float DefaultActivationThreshold { get; set; } = 0.25f;

    public TimeSpan MembraneHalfLife { get; set; } = TimeSpan.FromSeconds(5);

    [Range(0.01, 1000.0)]
    public float MaxExcitatoryRowBudget { get; set; } = 4.0f;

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

    [Range(0.0001, 1.0)]
    public float MinimumEligibilityFloor { get; set; } = 0.05f;

    [Range(16, 1_000_000)]
    public int MaxRetainedTraces { get; set; } = 1024;
}

public sealed class BrainStreamOptions
{
    [Range(16, 1_000_000)]
    public int MaxRetainedSignalsPerTopic { get; set; } = 4096;

    [Range(16, 1_000_000)]
    public int SubscriberBufferCapacity { get; set; } = 1024;

    public StreamBackpressureMode BackpressureMode { get; set; } = StreamBackpressureMode.DropOldest;
}

[OptionsValidator]
public sealed partial class GeneratedBrainOptionsValidator : IValidateOptions<BrainOptions>;

public sealed class BrainDomainOptionsValidator : IValidateOptions<BrainOptions>
{
    public static BrainDomainOptionsValidator Instance { get; } = new();
    private static readonly GeneratedBrainOptionsValidator GeneratedValidator = new();

    public ValidateOptionsResult Validate(string? name, BrainOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var generated = GeneratedValidator.Validate(name, options);
        if (generated.Failed)
        {
            return generated;
        }

        var failures = new List<string>();
        if (options.Propagation.MembraneHalfLife <= TimeSpan.Zero)
        {
            failures.Add("Propagation.MembraneHalfLife must be greater than TimeSpan.Zero.");
        }

        ValidateDomainInvariants(options, failures);
        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    internal static ValidatedBrainSettings FreezeOrThrow(BrainOptions options, string? optionsName = null)
    {
        var result = Instance.Validate(optionsName, options);
        if (result.Failed)
        {
            throw new OptionsValidationException(optionsName ?? Options.DefaultName, typeof(BrainOptions), result.Failures);
        }

        return new ValidatedBrainSettings(
            DefaultActivationThreshold: new ActivationThreshold(options.Propagation.DefaultActivationThreshold),
            MembraneHalfLife: options.Propagation.MembraneHalfLife,
            MaxExcitatoryRowBudget: options.Propagation.MaxExcitatoryRowBudget,
            DefaultMaxPropagationHops: options.Propagation.DefaultMaxPropagationHops,
            DefaultMaxFrontierWidth: options.Propagation.DefaultMaxFrontierWidth,
            PlasticityLearningRate: new LearningRate(options.Plasticity.LearningRate),
            PlasticityHopDecay: new DecayFactor(options.Plasticity.HopDecayFactor),
            MinimumEligibilityFloor: options.Plasticity.MinimumEligibilityFloor,
            MaxRetainedTraces: options.Plasticity.MaxRetainedTraces,
            MaxRetainedSignalsPerTopic: options.Streams.MaxRetainedSignalsPerTopic,
            SubscriberBufferCapacity: options.Streams.SubscriberBufferCapacity,
            BackpressureMode: options.Streams.BackpressureMode);
    }

    private static void ValidateDomainInvariants(BrainOptions options, List<string> failures)
    {
        try { _ = new ActivationThreshold(options.Propagation.DefaultActivationThreshold); }
        catch (ArgumentOutOfRangeException ex) { failures.Add($"Propagation.DefaultActivationThreshold: {ex.Message}"); }

        try { _ = new LearningRate(options.Plasticity.LearningRate); }
        catch (ArgumentOutOfRangeException ex) { failures.Add($"Plasticity.LearningRate: {ex.Message}"); }

        try { _ = new DecayFactor(options.Plasticity.HopDecayFactor); }
        catch (ArgumentOutOfRangeException ex) { failures.Add($"Plasticity.HopDecayFactor: {ex.Message}"); }

        if (!Enum.IsDefined(options.Streams.BackpressureMode))
        {
            failures.Add($"Streams.BackpressureMode '{options.Streams.BackpressureMode}' is not a valid enum value.");
        }
    }
}

internal sealed record ValidatedBrainSettings(
    ActivationThreshold DefaultActivationThreshold,
    TimeSpan MembraneHalfLife,
    float MaxExcitatoryRowBudget,
    int DefaultMaxPropagationHops,
    int DefaultMaxFrontierWidth,
    LearningRate PlasticityLearningRate,
    DecayFactor PlasticityHopDecay,
    float MinimumEligibilityFloor,
    int MaxRetainedTraces,
    int MaxRetainedSignalsPerTopic,
    int SubscriberBufferCapacity,
    StreamBackpressureMode BackpressureMode);
