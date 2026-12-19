using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(NeuronIdJsonConverter))]
public readonly record struct NeuronId
{
    private const string Shape = "A neuron id has the shape brain/type/key with a valid brain id, a type without '/' and a non-empty key.";

    public NeuronId(BrainId brain, string type, string key)
    {
        if (brain.Value is null) { throw new ArgumentException("A neuron id needs a brain.", nameof(brain)); }
        if (!IsType(type)) { throw new ArgumentException("A neuron type is non-empty and has no '/' or control characters.", nameof(type)); }
        if (string.IsNullOrEmpty(key) || key.Any(char.IsControl)) { throw new ArgumentException("A neuron key is non-empty and has no control characters.", nameof(key)); }
        Brain = brain;
        Type = type;
        Key = key;
    }

    public BrainId Brain { get; }

    public string Type { get; }

    public string Key { get; }

    public void Deconstruct(out BrainId brain, out string type, out string key)
    {
        brain = Brain;
        type = Type;
        key = Key;
    }

    public Identity.CompoundGrainKey ToCompoundGrainKey() => Identity.CompoundGrainKey.FromNeuronId(this);

    public static NeuronId Parse(string text)
        => TryParse(text, out var id) ? id : throw new FormatException(Shape);

    public static bool TryParse([NotNullWhen(true)] string? text, out NeuronId id)
    {
        id = default;
        if (Identity.CompoundGrainKey.TryParse(text, out var compound) && !compound.Brain.IsSystem && IsType(compound.Type))
        {
            id = compound.ToNeuronId();
            return true;
        }
        return false;
    }

    public override string ToString() => Type is null ? string.Empty : $"{Brain.Value}/{Type}/{Key}";

    private static bool IsType([NotNullWhen(true)] string? type)
        => !string.IsNullOrEmpty(type) && !type.Any(c => char.IsControl(c) || c == '/');

    internal sealed class NeuronIdJsonConverter : JsonConverter<NeuronId>
    {
        public override NeuronId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String) { throw new JsonException(Shape); }
            return TryParse(reader.GetString(), out var id) ? id : throw new JsonException(Shape);
        }

        public override void Write(Utf8JsonWriter writer, NeuronId value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString());
    }
}
