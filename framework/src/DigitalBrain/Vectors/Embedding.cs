using System.Numerics.Tensors;
using System.Text.Json.Serialization;

namespace DigitalBrain;

public sealed class Embedding : IEquatable<Embedding>
{
    private readonly float[] _values;

    [JsonConstructor]
    public Embedding(string space, float[] values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(space);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length == 0) { throw new ArgumentException("Embedding values cannot be empty.", nameof(values)); }

        var copy = new float[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            if (!float.IsFinite(values[i])) { throw new ArgumentOutOfRangeException(nameof(values), "Embedding values must be finite."); }
            copy[i] = values[i];
        }

        Space = space;
        _values = copy;
    }

    public string Space { get; }

    public float[] Values => [.. _values];

    [JsonIgnore]
    public int Dimensions => _values.Length;

    [JsonIgnore]
    public ReadOnlySpan<float> Span => _values;

    public Embedding ToUnit()
    {
        var norm = TensorPrimitives.Norm(_values);
        if (norm <= DgiMath.Epsilon) { throw new InvalidOperationException("Cannot normalize a zero-magnitude embedding."); }

        var normalized = new float[_values.Length];
        TensorPrimitives.Divide(_values, norm, normalized);
        return new Embedding(Space, normalized);
    }

    public float CosineSimilarityTo(Embedding other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (!string.Equals(Space, other.Space, StringComparison.Ordinal) || Dimensions != other.Dimensions)
        {
            throw new InvalidOperationException(
                $"Cannot compare embeddings from space '{Space}' ({Dimensions}d) and '{other.Space}' ({other.Dimensions}d).");
        }

        var similarity = TensorPrimitives.CosineSimilarity(_values, other._values);
        return float.IsFinite(similarity) ? Math.Clamp(similarity, -1f, 1f) : 0f;
    }

    public bool Matches(Embedding? other, float minSimilarity)
    {
        if (other is null || !string.Equals(Space, other.Space, StringComparison.Ordinal) || Dimensions != other.Dimensions)
        {
            return false;
        }

        return CosineSimilarityTo(other) >= minSimilarity;
    }

    public bool Equals(Embedding? other)
        => other is not null
            && string.Equals(Space, other.Space, StringComparison.Ordinal)
            && _values.AsSpan().SequenceEqual(other._values);

    public override bool Equals(object? obj) => obj is Embedding other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Space, StringComparer.Ordinal);
        for (var i = 0; i < _values.Length; i++) { hash.Add(_values[i]); }
        return hash.ToHashCode();
    }
}
