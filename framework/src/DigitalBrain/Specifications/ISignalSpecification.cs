using System.Text.Json.Serialization;
using DigitalBrain.Vectors;

namespace DigitalBrain.Specifications;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$signalSpec")]
[JsonDerivedType(typeof(AnySignalSpecification), "any")]
[JsonDerivedType(typeof(SignalContractSpecification), "contract")]
[JsonDerivedType(typeof(SemanticProximitySignalSpecification), "semantic")]
public interface ISignalSpecification
{
    bool IsSerializable { get; }

    bool IsSatisfiedBy(SignalEnvelope envelope);
}

public static class SignalSpecifications
{
    public static ISignalSpecification Any() => AnySignalSpecification.Instance;

    public static ISignalSpecification OfType<TSignal>() where TSignal : Signal
        => new SignalContractSpecification(SignalTypeId.Of<TSignal>());

    public static ISignalSpecification OfContract(SignalTypeId contractId)
        => new SignalContractSpecification(contractId);

    public static ISignalSpecification NearMeaning(EmbeddingVector targetMeaning, float minimumSimilarity = 0.75f)
        => new SemanticProximitySignalSpecification(targetMeaning, minimumSimilarity);

    public static ISignalSpecification Where<TSignal>(Func<TSignal, bool> predicate, string description)
        where TSignal : Signal
        => new PredicateSignalSpecification<TSignal>(predicate, description);
}

public sealed record AnySignalSpecification : ISignalSpecification
{
    public static AnySignalSpecification Instance { get; } = new();

    [JsonIgnore]
    public bool IsSerializable => true;

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return true;
    }
}

public sealed record SignalContractSpecification(SignalTypeId ExpectedSignalType) : ISignalSpecification
{
    [JsonIgnore]
    public bool IsSerializable => true;

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.SignalType == ExpectedSignalType;
    }
}

public sealed record SemanticProximitySignalSpecification : ISignalSpecification
{
    [JsonConstructor]
    public SemanticProximitySignalSpecification(EmbeddingVector targetMeaning, float minimumSimilarity = 0.75f)
    {
        ArgumentNullException.ThrowIfNull(targetMeaning);
        TargetMeaning = targetMeaning;
        MinimumSimilarity = Math.Clamp(minimumSimilarity, -1f, 1f);
    }

    public EmbeddingVector TargetMeaning { get; }

    public float MinimumSimilarity { get; }

    [JsonIgnore]
    public bool IsSerializable => true;

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Payload is not ISemanticSignal semantic
            || semantic.Meaning.Space != TargetMeaning.Space
            || semantic.Meaning.Dimensions != TargetMeaning.Dimensions)
        {
            return false;
        }

        return TargetMeaning.CosineSimilarityTo(semantic.Meaning) >= MinimumSimilarity;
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

    public bool IsSerializable => false;

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.Payload is TSignal typed && _predicate(typed);
    }
}
