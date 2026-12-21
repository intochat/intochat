using System.Collections.Immutable;
using System.Numerics.Tensors;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace DigitalBrain;

public sealed class Embedding : IEquatable<Embedding>
{
    public Embedding(string space, ReadOnlySpan<float> values)
        : this(space, ImmutableCollectionsMarshal.AsImmutableArray(values.ToArray()))
    {
    }

    [JsonConstructor]
    [OverloadResolutionPriority(1)]
    public Embedding(string space, ImmutableArray<float> values)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(space);
        if (values.IsDefaultOrEmpty)
        {
            throw new ArgumentException("Embedding values cannot be empty.", nameof(values));
        }

        var span = values.AsSpan();
        for (var i = 0; i < span.Length; i++)
        {
            if (!float.IsFinite(span[i]))
            {
                throw new ArgumentOutOfRangeException(nameof(values), "Embedding values must be finite.");
            }
        }

        Space = space;
        Values = values;
    }

    public string Space { get; }

    public ImmutableArray<float> Values { get; }

    [JsonIgnore]
    public int Dimensions => Values.Length;

    [JsonIgnore]
    public ReadOnlySpan<float> Span => Values.AsSpan();

    public Embedding ToUnit()
    {
        var span = Values.AsSpan();
        var norm = TensorPrimitives.Norm(span);
        if (norm <= 1e-6f)
        {
            throw new InvalidOperationException("Cannot normalize a zero-magnitude embedding.");
        }

        var normalized = new float[span.Length];
        TensorPrimitives.Divide(span, norm, normalized);
        return new Embedding(Space, ImmutableCollectionsMarshal.AsImmutableArray(normalized));
    }

    public float CosineSimilarityTo(Embedding other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (!string.Equals(Space, other.Space, StringComparison.Ordinal) || Dimensions != other.Dimensions)
        {
            throw new InvalidOperationException(
                $"Cannot compare embeddings from space '{Space}' ({Dimensions}d) and '{other.Space}' ({other.Dimensions}d).");
        }

        var similarity = TensorPrimitives.CosineSimilarity(Values.AsSpan(), other.Values.AsSpan());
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
            && Values.AsSpan().SequenceEqual(other.Values.AsSpan());

    public override bool Equals(object? obj) => obj is Embedding other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Space, StringComparer.Ordinal);
        var span = Values.AsSpan();
        for (var i = 0; i < span.Length; i++) { hash.Add(span[i]); }
        return hash.ToHashCode();
    }
}
