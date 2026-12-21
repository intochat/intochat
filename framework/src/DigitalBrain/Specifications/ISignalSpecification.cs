using System.Text.Json.Serialization;
using DigitalBrain.Vectors;

namespace DigitalBrain.Specifications;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$signalSpec")]
[JsonDerivedType(typeof(AnySignalSpecification), "any")]
[JsonDerivedType(typeof(SignalContractSpecification), "contract")]
[JsonDerivedType(typeof(SemanticProximitySignalSpecification), "semantic")]
[JsonDerivedType(typeof(PayloadTextContainsSignalSpecification), "payloadContains")]
[JsonDerivedType(typeof(CompositeAndSignalSpecification), "and")]
public interface ISignalSpecification
{
    bool IsSatisfiedBy(SignalEnvelope envelope);
}

public static class SignalSpecifications
{
    public static ISignalSpecification Any() => AnySignalSpecification.Instance;

    public static ISignalSpecification OfType<TSignal>() where TSignal : Signal
        => new SignalContractSpecification(SignalTypeId.Of<TSignal>());

    public static ISignalSpecification OfContract(SignalTypeId contractId)
        => new SignalContractSpecification(contractId);

    public static ISignalSpecification NearMeaning(EmbeddingVector targetMeaning, float minimumSimilarity)
        => new SemanticProximitySignalSpecification(targetMeaning, minimumSimilarity);

    public static ISignalSpecification PayloadContains(string requiredSubstring, bool ignoreCase = true)
        => new PayloadTextContainsSignalSpecification(requiredSubstring, ignoreCase);

    public static ISignalSpecification And(this ISignalSpecification left, ISignalSpecification right)
        => new CompositeAndSignalSpecification([left, right]);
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
    [JsonConstructor]
    public SemanticProximitySignalSpecification(EmbeddingVector targetMeaning, float minimumSimilarity)
    {
        ArgumentNullException.ThrowIfNull(targetMeaning);
        TargetMeaning = targetMeaning;
        MinimumSimilarity = Math.Clamp(minimumSimilarity, -1f, 1f);
    }

    public EmbeddingVector TargetMeaning { get; }

    public float MinimumSimilarity { get; }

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

public sealed record PayloadTextContainsSignalSpecification : ISignalSpecification
{
    [JsonConstructor]
    public PayloadTextContainsSignalSpecification(string requiredSubstring, bool ignoreCase = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requiredSubstring);
        RequiredSubstring = requiredSubstring;
        IgnoreCase = ignoreCase;
    }

    public string RequiredSubstring { get; }

    public bool IgnoreCase { get; }

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var comparison = IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return envelope.Payload.ToString().Contains(RequiredSubstring, comparison);
    }
}

public sealed record CompositeAndSignalSpecification(IReadOnlyList<ISignalSpecification> Specifications)
    : ISignalSpecification
{
    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return Specifications.All(spec => spec.IsSatisfiedBy(envelope));
    }
}
