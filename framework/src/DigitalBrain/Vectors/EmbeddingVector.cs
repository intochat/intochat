using System.Diagnostics.CodeAnalysis;
using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;

namespace DigitalBrain.Vectors;

[JsonConverter(typeof(ParsableStringJsonConverter<VectorSpaceId>))]
public readonly record struct VectorSpaceId : IParsable<VectorSpaceId>
{
    public static VectorSpaceId Canonical384 { get; } = new("procrustes-universal-384-v1");

    public VectorSpaceId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public string Value { get; }

    public static VectorSpaceId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid VectorSpaceId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out VectorSpaceId result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s)) { return false; }
        result = new VectorSpaceId(s);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}

public sealed class IncompatibleVectorSpaceException(string message) : InvalidOperationException(message);

[JsonConverter(typeof(EmbeddingVectorJsonConverter))]
public sealed class EmbeddingVector : IEquatable<EmbeddingVector>
{
    private readonly float[] _components;

    public EmbeddingVector(VectorSpaceId space, ReadOnlySpan<float> components)
        : this(space, CopyValidatedComponents(components))
    {
    }

    public EmbeddingVector(VectorSpaceId space, ReadOnlyMemory<float> components)
        : this(space, CopyValidatedComponents(components.Span))
    {
    }

    private EmbeddingVector(VectorSpaceId space, float[] ownedComponents)
    {
        if (string.IsNullOrWhiteSpace(space.Value))
        {
            throw new ArgumentException("EmbeddingVector requires a non-empty VectorSpaceId.", nameof(space));
        }

        Space = space;
        _components = ownedComponents;
    }

    public VectorSpaceId Space { get; }

    public ReadOnlyMemory<float> Components => _components;

    public int Dimensions => _components.Length;

    public ReadOnlySpan<float> Span => _components;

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
        return new EmbeddingVector(Space, unit);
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
    {
        var hash = new HashCode();
        hash.Add(Space);
        hash.AddBytes(MemoryMarshal.AsBytes(_components.AsSpan()));
        return hash.ToHashCode();
    }

    internal static EmbeddingVector FromOwnedArray(VectorSpaceId space, float[] ownedComponents)
    {
        ValidateComponents(ownedComponents);
        return new EmbeddingVector(space, ownedComponents);
    }

    private static float[] CopyValidatedComponents(ReadOnlySpan<float> components)
    {
        ValidateComponents(components);
        return components.ToArray();
    }

    private static void ValidateComponents(ReadOnlySpan<float> components)
    {
        if (components.IsEmpty)
        {
            throw new ArgumentException("EmbeddingVector requires at least one dimension.", nameof(components));
        }

        for (var i = 0; i < components.Length; i++)
        {
            if (!float.IsFinite(components[i]))
            {
                throw new ArgumentOutOfRangeException(nameof(components), $"EmbeddingVector component at index {i} must be finite.");
            }
        }
    }
}

public sealed class EmbeddingVectorJsonConverter : JsonConverter<EmbeddingVector>
{
    public override EmbeddingVector Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { throw new JsonException("Expected StartObject for EmbeddingVector."); }
        VectorSpaceId? space = null;
        float[]? components = null;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType == JsonTokenType.PropertyName)
            {
                ReadEmbeddingProperty(ref reader, ref space, ref components);
            }
        }

        return space is { } validSpace && components is { Length: > 0 }
            ? EmbeddingVector.FromOwnedArray(validSpace, components)
            : throw new JsonException("EmbeddingVector JSON requires non-empty 'space' and 'components'.");
    }

    private static void ReadEmbeddingProperty(ref Utf8JsonReader reader, ref VectorSpaceId? space, ref float[]? components)
    {
        var prop = reader.GetString();
        if (!reader.Read()) { throw new JsonException("Unexpected end of JSON while reading EmbeddingVector property."); }
        if (string.Equals(prop, "space", StringComparison.OrdinalIgnoreCase)) { space = new VectorSpaceId(reader.GetString() ?? string.Empty); }
        else if (string.Equals(prop, "components", StringComparison.OrdinalIgnoreCase)) { components = ReadFloatArray(ref reader); }
        else { reader.Skip(); }
    }

    public override void Write(Utf8JsonWriter writer, EmbeddingVector value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        writer.WriteString("space", value.Space.Value);
        writer.WritePropertyName("components");
        writer.WriteStartArray();
        var span = value.Span;
        for (var i = 0; i < span.Length; i++)
        {
            writer.WriteNumberValue(span[i]);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static float[] ReadFloatArray(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Expected StartArray for EmbeddingVector components.");
        }

        var values = new List<float>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            values.Add(reader.GetSingle());
        }

        return [.. values];
    }
}

public interface ISemanticNeuron : INeuron
{
    EmbeddingVector Meaning { get; }
}

public interface ISemanticSignal
{
    EmbeddingVector Meaning { get; }
}
