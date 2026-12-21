using System.Text.Json.Serialization;
using DigitalBrain.Vectors;

namespace DigitalBrain.Specifications;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$spec")]
[JsonDerivedType(typeof(AnyNeuronSpecification), "any")]
[JsonDerivedType(typeof(NeuronAddressSpecification), "address")]
[JsonDerivedType(typeof(NeuronTypeSpecification), "type")]
[JsonDerivedType(typeof(CapabilityNeuronSpecification), "capability")]
[JsonDerivedType(typeof(SemanticProximityNeuronSpecification), "semantic")]
[JsonDerivedType(typeof(CompositeAndNeuronSpecification), "and")]
public interface INeuronSpecification
{
    bool IsSatisfiedBy(INeuron candidate);
}

public static class NeuronSpecifications
{
    public static INeuronSpecification Any() => AnyNeuronSpecification.Instance;

    public static INeuronSpecification ForNeuron(NeuronId id) => new NeuronAddressSpecification(id.Type, id.Key);

    public static INeuronSpecification ForAddress(NeuronType type, NeuronKey key) => new NeuronAddressSpecification(type, key);

    public static INeuronSpecification ForType(NeuronType neuronType) => new NeuronTypeSpecification(neuronType);

    public static INeuronSpecification ForCapability(CapabilityId capability) => new CapabilityNeuronSpecification(capability);

    public static INeuronSpecification NearMeaning(
        SemanticVector targetMeaning,
        float minimumSimilarity = 0.75f,
        IVectorSimilarityMetric? metric = null)
        => new SemanticProximityNeuronSpecification(targetMeaning, minimumSimilarity, metric);

    public static INeuronSpecification And(this INeuronSpecification left, INeuronSpecification right)
        => new CompositeAndNeuronSpecification([left, right]);
}

public sealed record AnyNeuronSpecification : INeuronSpecification
{
    public static AnyNeuronSpecification Instance { get; } = new();

    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return true;
    }
}

public sealed record NeuronAddressSpecification(NeuronType NeuronType, NeuronKey Key) : INeuronSpecification
{
    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return candidate.Id.Type == NeuronType && candidate.Id.Key == Key;
    }
}

public sealed record NeuronTypeSpecification(NeuronType NeuronType) : INeuronSpecification
{
    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return candidate.Id.Type == NeuronType;
    }
}

public sealed record CapabilityNeuronSpecification(CapabilityId RequiredCapability) : INeuronSpecification
{
    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return candidate.Capabilities.Any(cap => cap.Satisfies(RequiredCapability));
    }
}

public sealed record SemanticProximityNeuronSpecification : INeuronSpecification
{
    private readonly IVectorSimilarityMetric _metric;

    [JsonConstructor]
    public SemanticProximityNeuronSpecification(SemanticVector targetMeaning, float minimumSimilarity = 0.75f)
        : this(targetMeaning, minimumSimilarity, null)
    {
    }

    public SemanticProximityNeuronSpecification(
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

    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.MeaningAnchor is null || candidate.MeaningAnchor.Space != TargetMeaning.Space)
        {
            return false;
        }

        return _metric.ComputeSimilarity(TargetMeaning, candidate.MeaningAnchor) >= MinimumSimilarity;
    }
}

public sealed record CompositeAndNeuronSpecification(IReadOnlyList<INeuronSpecification> Specifications)
    : INeuronSpecification
{
    public bool IsSatisfiedBy(INeuron candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return Specifications.All(spec => spec.IsSatisfiedBy(candidate));
    }
}
