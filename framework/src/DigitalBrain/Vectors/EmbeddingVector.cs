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

public sealed class EmbeddingVector : IEquatable<EmbeddingVector>
{
    private readonly float[] _components;

    [JsonConstructor]
    public EmbeddingVector(VectorSpaceId space, ReadOnlyMemory<float> components)
    {
        if (string.IsNullOrWhiteSpace(space.Value))
        {
            throw new ArgumentException("EmbeddingVector requires a non-empty VectorSpaceId.", nameof(space));
        }

        if (components.IsEmpty)
        {
            throw new ArgumentException("EmbeddingVector requires at least one dimension.", nameof(components));
        }

        Space = space;
        _components = components.ToArray();
    }

    public EmbeddingVector(VectorSpaceId space, ReadOnlySpan<float> components)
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

    public EmbeddingVector ToUnitVector()
    {
        var norm = EuclideanNorm;
        if (norm <= 1e-12f)
        {
            throw new InvalidOperationException("Cannot normalize a zero-magnitude EmbeddingVector.");
        }

        var unit = new float[_components.Length];
        TensorPrimitives.Divide(_components, norm, unit);
        return new EmbeddingVector(Space, unit.AsMemory());
    }

    public float CosineSimilarityTo(EmbeddingVector other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Space != other.Space || Dimensions != other.Dimensions)
        {
            throw new IncompatibleVectorSpaceException(
                $"Cannot compare EmbeddingVector in space '{Space}' ({Dimensions}D) with space '{other.Space}' ({other.Dimensions}D).");
        }

        return TensorPrimitives.CosineSimilarity(_components, other._components);
    }

    public bool Equals(EmbeddingVector? other)
        => other is not null
           && Space == other.Space
           && _components.AsSpan().SequenceEqual(other._components);

    public override bool Equals(object? obj) => obj is EmbeddingVector other && Equals(other);

    public override int GetHashCode()
        => HashCode.Combine(Space, Dimensions, _components[0], _components[^1]);
}

public interface ISemanticNeuron : INeuron
{
    EmbeddingVector Meaning { get; }
}

public interface ISemanticSignal
{
    EmbeddingVector Meaning { get; }
}
