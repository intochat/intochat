using System.Collections.Immutable;
using System.Text.Json.Serialization;
using DigitalBrain.Vectors;

namespace DigitalBrain.Specifications;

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
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new CompositeAndNeuronSpecification([left, right]);
    }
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
        if (!float.IsFinite(minimumSimilarity))
        {
            throw new ArgumentOutOfRangeException(nameof(minimumSimilarity), "MinimumSimilarity must be finite.");
        }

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

public sealed class CompositeAndNeuronSpecification : INeuronSpecification, IEquatable<CompositeAndNeuronSpecification>
{
    private readonly ImmutableArray<INeuronSpecification> _specifications;

    [JsonConstructor]
    public CompositeAndNeuronSpecification(IReadOnlyList<INeuronSpecification> specifications)
    {
        ArgumentNullException.ThrowIfNull(specifications);
        if (specifications.Count == 0)
        {
            throw new ArgumentException("CompositeAndNeuronSpecification requires at least one specification.", nameof(specifications));
        }

        foreach (var spec in specifications)
        {
            ArgumentNullException.ThrowIfNull(spec, nameof(specifications));
        }

        _specifications = [.. specifications];
    }

    public IReadOnlyList<INeuronSpecification> Specifications => _specifications;

    [JsonIgnore]
    public bool MatchesExternalStimulus => _specifications.All(static s => s.MatchesExternalStimulus);

    public bool IsSatisfiedBy(NeuronId neuronId, EmbeddingVector? meaning = null)
        => _specifications.All(spec => spec.IsSatisfiedBy(neuronId, meaning));

    public bool Equals(CompositeAndNeuronSpecification? other)
        => other is not null && _specifications.AsSpan().SequenceEqual(other._specifications.AsSpan());

    public override bool Equals(object? obj) => obj is CompositeAndNeuronSpecification other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var spec in _specifications) { hash.Add(spec); }
        return hash.ToHashCode();
    }
}
