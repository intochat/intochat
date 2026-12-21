using System.Numerics.Tensors;
using System.Text.Json.Serialization;

namespace DigitalBrain.Vectors;

public readonly record struct VectorSpaceId
{
    [JsonConstructor]
    public VectorSpaceId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value ?? string.Empty;
}

public sealed class IncompatibleVectorSpaceException(string message) : InvalidOperationException(message);

public sealed class SemanticVector : IEquatable<SemanticVector>
{
    private readonly float[] _components;

    [JsonConstructor]
    public SemanticVector(VectorSpaceId space, ReadOnlyMemory<float> components)
    {
        if (string.IsNullOrWhiteSpace(space.Value))
        {
            throw new ArgumentException("SemanticVector requires a non-empty VectorSpaceId.", nameof(space));
        }

        if (components.IsEmpty)
        {
            throw new ArgumentException("SemanticVector requires at least one dimension.", nameof(components));
        }

        Space = space;
        _components = components.ToArray();
    }

    public SemanticVector(VectorSpaceId space, ReadOnlySpan<float> components)
        : this(space, components.ToArray().AsMemory())
    {
    }

    public VectorSpaceId Space { get; }

    public ReadOnlyMemory<float> Components => _components;

    [JsonIgnore]
    public int Dimensions => _components.Length;

    [JsonIgnore]
    public ReadOnlySpan<float> Span => _components;

    [JsonIgnore]
    public float EuclideanNorm => TensorPrimitives.Norm(_components);

    public SemanticVector ToUnitVector()
    {
        var norm = EuclideanNorm;
        if (norm <= 1e-12f)
        {
            throw new InvalidOperationException("Cannot normalize a zero-magnitude SemanticVector.");
        }

        var normalized = new float[_components.Length];
        TensorPrimitives.Divide(_components, norm, normalized);
        return new SemanticVector(Space, normalized.AsMemory());
    }

    public void EnsureCompatibleWith(SemanticVector other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Space != other.Space || Dimensions != other.Dimensions)
        {
            throw new IncompatibleVectorSpaceException(
                $"Cannot compare SemanticVector in space '{Space}' ({Dimensions}D) with space '{other.Space}' ({other.Dimensions}D). Project through an explicit IVectorSpaceProjector first.");
        }
    }

    public bool IsApproximatelyEqualTo(SemanticVector other, float maxEuclideanDistance = 1e-5f)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Space == other.Space
               && Dimensions == other.Dimensions
               && TensorPrimitives.Distance(_components, other._components) <= maxEuclideanDistance;
    }

    public bool Equals(SemanticVector? other)
        => other is not null
           && Space == other.Space
           && _components.AsSpan().SequenceEqual(other._components);

    public override bool Equals(object? obj) => obj is SemanticVector other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Space);
        hash.Add(Dimensions);
        if (_components.Length > 0)
        {
            hash.Add(_components[0]);
            hash.Add(_components[^1]);
        }

        return hash.ToHashCode();
    }
}

public interface IVectorSimilarityMetric
{
    float ComputeSimilarity(SemanticVector left, SemanticVector right);
}

public sealed class TensorCosineSimilarityMetric : IVectorSimilarityMetric
{
    public static TensorCosineSimilarityMetric Instance { get; } = new();

    public float ComputeSimilarity(SemanticVector left, SemanticVector right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        left.EnsureCompatibleWith(right);
        return TensorPrimitives.CosineSimilarity(left.Span, right.Span);
    }
}

public sealed class TensorDotProductSimilarityMetric : IVectorSimilarityMetric
{
    public static TensorDotProductSimilarityMetric Instance { get; } = new();

    public float ComputeSimilarity(SemanticVector left, SemanticVector right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        left.EnsureCompatibleWith(right);
        return TensorPrimitives.Dot(left.Span, right.Span);
    }
}

public interface IVectorSpaceProjector
{
    VectorSpaceId SourceSpace { get; }

    VectorSpaceId TargetSpace { get; }

    SemanticVector Project(SemanticVector source);
}
