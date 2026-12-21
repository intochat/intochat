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

    bool IsSatisfiedBy(NeuronId neuronId, EmbeddingVector? meaning = null);
}

public static class NeuronSpecifications
{
    public static INeuronSpecification Any() => AnyNeuronSpecification.Instance;

    public static INeuronSpecification ForNeuron(NeuronId id) => new NeuronAddressSpecification(id.Type, id.Key);

    public static INeuronSpecification ForAddress(NeuronType type, NeuronKey key) => new NeuronAddressSpecification(type, key);

    public static INeuronSpecification ForType(NeuronType neuronType) => new NeuronTypeSpecification(neuronType);

    public static INeuronSpecification NearMeaning(EmbeddingVector targetMeaning, float minimumSimilarity)
        => new SemanticProximityNeuronSpecification(targetMeaning, minimumSimilarity);

    public static INeuronSpecification And(this INeuronSpecification left, INeuronSpecification right)
        => new CompositeAndNeuronSpecification([left, right]);
}

public sealed record AnyNeuronSpecification : INeuronSpecification
{
    public static AnyNeuronSpecification Instance { get; } = new();

    [JsonIgnore]
    public bool MatchesExternalStimulus => true;

    public bool IsSatisfiedBy(NeuronId neuronId, EmbeddingVector? meaning = null) => true;
}

public sealed record NeuronAddressSpecification(NeuronType NeuronType, NeuronKey Key) : INeuronSpecification
{
    [JsonIgnore]
    public bool MatchesExternalStimulus => false;

    public bool IsSatisfiedBy(NeuronId neuronId, EmbeddingVector? meaning = null)
        => neuronId.Type == NeuronType && neuronId.Key == Key;
}

public sealed record NeuronTypeSpecification(NeuronType NeuronType) : INeuronSpecification
{
    [JsonIgnore]
    public bool MatchesExternalStimulus => false;

    public bool IsSatisfiedBy(NeuronId neuronId, EmbeddingVector? meaning = null)
        => neuronId.Type == NeuronType;
}

public sealed record SemanticProximityNeuronSpecification : INeuronSpecification
{
    [JsonConstructor]
    public SemanticProximityNeuronSpecification(EmbeddingVector targetMeaning, float minimumSimilarity)
    {
        ArgumentNullException.ThrowIfNull(targetMeaning);
        TargetMeaning = targetMeaning;
        MinimumSimilarity = Math.Clamp(minimumSimilarity, -1f, 1f);
    }

    public EmbeddingVector TargetMeaning { get; }

    public float MinimumSimilarity { get; }

    [JsonIgnore]
    public bool MatchesExternalStimulus => false;

    public bool IsSatisfiedBy(NeuronId neuronId, EmbeddingVector? meaning = null)
    {
        if (meaning is null
            || meaning.Space != TargetMeaning.Space
            || meaning.Dimensions != TargetMeaning.Dimensions)
        {
            return false;
        }

        return TargetMeaning.CosineSimilarityTo(meaning) >= MinimumSimilarity;
    }
}

public sealed record CompositeAndNeuronSpecification(IReadOnlyList<INeuronSpecification> Specifications)
    : INeuronSpecification
{
    [JsonIgnore]
    public bool MatchesExternalStimulus => Specifications.All(static s => s.MatchesExternalStimulus);

    public bool IsSatisfiedBy(NeuronId neuronId, EmbeddingVector? meaning = null)
        => Specifications.All(spec => spec.IsSatisfiedBy(neuronId, meaning));
}
