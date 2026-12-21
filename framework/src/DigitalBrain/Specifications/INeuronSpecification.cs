using System.Text.Json.Serialization;
using DigitalBrain.Vectors;

namespace DigitalBrain.Specifications;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$neuronSpec")]
[JsonDerivedType(typeof(AnyNeuronSpecification), "any")]
[JsonDerivedType(typeof(NeuronAddressSpecification), "address")]
[JsonDerivedType(typeof(NeuronTypeSpecification), "type")]
[JsonDerivedType(typeof(SemanticProximityNeuronSpecification), "semantic")]
[JsonDerivedType(typeof(CompositeAndNeuronSpecification), "and")]
public interface INeuronSpecification
{
    bool MatchesExternalStimulus { get; }

    bool IsSatisfiedBy(INeuron candidate);
}

public static class NeuronSpecifications
{
    public static INeuronSpecification Any() => AnyNeuronSpecification.Instance;

    public static INeuronSpecification ForNeuron(NeuronId id) => new NeuronAddressSpecification(id.Type, id.Key);

    public static INeuronSpecification ForAddress(NeuronType type, NeuronKey key) => new NeuronAddressSpecification(type, key);

    public static INeuronSpecification ForType(NeuronType neuronType) => new NeuronTypeSpecification(neuronType);

    public static INeuronSpecification NearMeaning(EmbeddingVector targetMeaning, float minimumSimilarity = 0.75f)
        => new SemanticProximityNeuronSpecification(targetMeaning, minimumSimilarity);

    public static INeuronSpecification And(this INeuronSpecification left, INeuronSpecification right)
        => new CompositeAndNeuronSpecification([left, right]);
}

public sealed record AnyNeuronSpecification : INeuronSpecification
{
    public static AnyNeuronSpecification Instance { get; } = new();

    public bool MatchesExternalStimulus => true;

    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return true;
    }
}

public sealed record NeuronAddressSpecification(NeuronType NeuronType, NeuronKey Key) : INeuronSpecification
{
    public bool MatchesExternalStimulus => false;

    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return candidate.Id.Type == NeuronType && candidate.Id.Key == Key;
    }
}

public sealed record NeuronTypeSpecification(NeuronType NeuronType) : INeuronSpecification
{
    public bool MatchesExternalStimulus => false;

    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return candidate.Id.Type == NeuronType;
    }
}

public sealed record SemanticProximityNeuronSpecification : INeuronSpecification
{
    [JsonConstructor]
    public SemanticProximityNeuronSpecification(EmbeddingVector targetMeaning, float minimumSimilarity = 0.75f)
    {
        ArgumentNullException.ThrowIfNull(targetMeaning);
        TargetMeaning = targetMeaning;
        MinimumSimilarity = Math.Clamp(minimumSimilarity, -1f, 1f);
    }

    public EmbeddingVector TargetMeaning { get; }

    public float MinimumSimilarity { get; }

    public bool MatchesExternalStimulus => false;

    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate is not ISemanticNeuron semantic
            || semantic.Meaning.Space != TargetMeaning.Space
            || semantic.Meaning.Dimensions != TargetMeaning.Dimensions)
        {
            return false;
        }

        return TargetMeaning.CosineSimilarityTo(semantic.Meaning) >= MinimumSimilarity;
    }
}

public sealed record CompositeAndNeuronSpecification(IReadOnlyList<INeuronSpecification> Specifications)
    : INeuronSpecification
{
    public bool MatchesExternalStimulus => Specifications.All(static s => s.MatchesExternalStimulus);

    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return Specifications.All(spec => spec.IsSatisfiedBy(candidate));
    }
}
