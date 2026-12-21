using System.Collections.Immutable;
using System.Text.Json.Serialization;
using DigitalBrain.Vectors;

namespace DigitalBrain.Specifications;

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

    public static ISignalSpecification TextContains(string requiredSubstring, bool ignoreCase = true)
        => new TextContainsSignalSpecification(requiredSubstring, ignoreCase);

    public static ISignalSpecification And(this ISignalSpecification left, ISignalSpecification right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new CompositeAndSignalSpecification([left, right]);
    }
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
        if (!float.IsFinite(minimumSimilarity))
        {
            throw new ArgumentOutOfRangeException(nameof(minimumSimilarity), "MinimumSimilarity must be finite.");
        }

        TargetMeaning = targetMeaning;
        MinimumSimilarity = Math.Clamp(minimumSimilarity, -1f, 1f);
    }

    public EmbeddingVector TargetMeaning { get; }

    public float MinimumSimilarity { get; }

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        var meaning = envelope.Meaning ?? (envelope.Payload as ISemanticSignal)?.Meaning;
        if (meaning is null
            || meaning.Space != TargetMeaning.Space
            || meaning.Dimensions != TargetMeaning.Dimensions)
        {
            return false;
        }

        return TargetMeaning.CosineSimilarityTo(meaning) >= MinimumSimilarity;
    }
}

public sealed record TextContainsSignalSpecification : ISignalSpecification
{
    [JsonConstructor]
    public TextContainsSignalSpecification(string requiredSubstring, bool ignoreCase = true)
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
        if (envelope.Payload is not ITextSignal textSignal || string.IsNullOrEmpty(textSignal.Text))
        {
            return false;
        }

        var comparison = IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return textSignal.Text.Contains(RequiredSubstring, comparison);
    }
}

public sealed class CompositeAndSignalSpecification : ISignalSpecification, IEquatable<CompositeAndSignalSpecification>
{
    private readonly ImmutableArray<ISignalSpecification> _specifications;

    [JsonConstructor]
    public CompositeAndSignalSpecification(IReadOnlyList<ISignalSpecification> specifications)
    {
        ArgumentNullException.ThrowIfNull(specifications);
        if (specifications.Count == 0)
        {
            throw new ArgumentException("CompositeAndSignalSpecification requires at least one specification.", nameof(specifications));
        }

        foreach (var spec in specifications)
        {
            ArgumentNullException.ThrowIfNull(spec, nameof(specifications));
        }

        _specifications = [.. specifications];
    }

    public IReadOnlyList<ISignalSpecification> Specifications => _specifications;

    public bool IsSatisfiedBy(SignalEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return _specifications.All(spec => spec.IsSatisfiedBy(envelope));
    }

    public bool Equals(CompositeAndSignalSpecification? other)
        => other is not null && _specifications.AsSpan().SequenceEqual(other._specifications.AsSpan());

    public override bool Equals(object? obj) => obj is CompositeAndSignalSpecification other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var spec in _specifications) { hash.Add(spec); }
        return hash.ToHashCode();
    }
}
