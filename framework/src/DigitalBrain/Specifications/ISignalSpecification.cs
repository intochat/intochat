using System.Text.Json.Serialization;
using DigitalBrain.Vectors;

namespace DigitalBrain.Specifications;

public readonly record struct ProbabilityInterval
{
    public ProbabilityInterval(float lowerProbability, float upperProbability)
    {
        var low = Math.Clamp(lowerProbability, 0f, 1f);
        var high = Math.Clamp(upperProbability, 0f, 1f);
        LowerProbability = MathF.Min(low, high);
        UpperProbability = MathF.Max(low, high);
    }

    public float LowerProbability { get; }

    public float UpperProbability { get; }

    public float EpistemicUncertaintyWidth => UpperProbability - LowerProbability;

    public bool SatisfiesConfidencePolicy(float minimumLowerProbability = 0.55f, float maximumEpistemicWidth = 0.18f)
        => LowerProbability >= minimumLowerProbability && EpistemicUncertaintyWidth <= maximumEpistemicWidth;
}

public interface IConfidenceIntervalEstimator
{
    ProbabilityInterval EstimateConfidence(SignalEnvelope envelope);
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$signalSpec")]
[JsonDerivedType(typeof(AnySignalSpecification), "any")]
[JsonDerivedType(typeof(SignalContractSpecification), "contract")]
[JsonDerivedType(typeof(SemanticProximitySignalSpecification), "semantic")]
public interface ISignalSpecification
{
    bool IsSatisfiedBy(SignalEnvelope envelope);
}

public static class SignalSpecifications
{
    public static ISignalSpecification Any() => AnySignalSpecification.Instance;

    public static ISignalSpecification OfType<TSignal>() where TSignal : Signal
        => new SignalContractSpecification(SignalTypeId.FromSignalType<TSignal>());

    public static ISignalSpecification OfContract(SignalTypeId contractId)
        => new SignalContractSpecification(contractId);

    public static ISignalSpecification NearMeaning(
        SemanticVector targetMeaning,
        float minimumSimilarity = 0.75f,
        IVectorSimilarityMetric? metric = null)
        => new SemanticProximitySignalSpecification(targetMeaning, minimumSimilarity, metric);

    public static ISignalSpecification Where<TSignal>(Func<TSignal, bool> predicate, string description)
        where TSignal : Signal
        => new PredicateSignalSpecification<TSignal>(predicate, description);

    public static ISignalSpecification WithCalibratedConfidence(
        IConfidenceIntervalEstimator estimator,
        float minimumLowerProbability = 0.55f,
        float maximumEpistemicWidth = 0.18f)
        => new CalibratedConfidenceSignalSpecification(estimator, minimumLowerProbability, maximumEpistemicWidth);
}

public sealed record AnySignalSpecification : ISignalSpecification
{
    public static AnySignalSpecification Instance { get; } = new();

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return true;
    }
}

public sealed record SignalContractSpecification(SignalTypeId ExpectedSignalType) : ISignalSpecification
{
    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.SignalType == ExpectedSignalType;
    }
}

public sealed record SemanticProximitySignalSpecification : ISignalSpecification
{
    private readonly IVectorSimilarityMetric _metric;

    [JsonConstructor]
    public SemanticProximitySignalSpecification(SemanticVector targetMeaning, float minimumSimilarity = 0.75f)
        : this(targetMeaning, minimumSimilarity, null)
    {
    }

    public SemanticProximitySignalSpecification(
        SemanticVector targetMeaning,
        float minimumSimilarity,
        IVectorSimilarityMetric? metric)
    {
        ArgumentNullException.ThrowIfNull(targetMeaning);
        TargetMeaning = targetMeaning;
        MinimumSimilarity = Math.Clamp(minimumSimilarity, -1f, 1f);
        _metric = metric ?? TensorCosineSimilarityMetric.Instance;
    }

    public SemanticVector TargetMeaning { get; }

    public float MinimumSimilarity { get; }

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.MeaningVector is null || envelope.MeaningVector.Space != TargetMeaning.Space)
        {
            return false;
        }

        return _metric.ComputeSimilarity(TargetMeaning, envelope.MeaningVector) >= MinimumSimilarity;
    }
}

public sealed class PredicateSignalSpecification<TSignal> : ISignalSpecification
    where TSignal : Signal
{
    private readonly Func<TSignal, bool> _predicate;

    public PredicateSignalSpecification(Func<TSignal, bool> predicate, string description)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        _predicate = predicate;
        Description = description;
    }

    public string Description { get; }

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.Payload is TSignal typed && _predicate(typed);
    }
}

public sealed class CalibratedConfidenceSignalSpecification : ISignalSpecification
{
    private readonly IConfidenceIntervalEstimator _estimator;
    private readonly float _minimumLowerProbability;
    private readonly float _maximumEpistemicWidth;

    public CalibratedConfidenceSignalSpecification(
        IConfidenceIntervalEstimator estimator,
        float minimumLowerProbability = 0.55f,
        float maximumEpistemicWidth = 0.18f)
    {
        ArgumentNullException.ThrowIfNull(estimator);
        _estimator = estimator;
        _minimumLowerProbability = Math.Clamp(minimumLowerProbability, 0f, 1f);
        _maximumEpistemicWidth = Math.Clamp(maximumEpistemicWidth, 0f, 1f);
    }

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return _estimator.EstimateConfidence(envelope)
            .SatisfiesConfidencePolicy(_minimumLowerProbability, _maximumEpistemicWidth);
    }
}
