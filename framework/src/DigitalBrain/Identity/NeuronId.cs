using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(NeuronIdJsonConverter))]
public readonly record struct NeuronId
{
    public NeuronId(BrainId brain, NeuronType type, NeuronKey key)
    {
        if (string.IsNullOrEmpty(brain.Value)) { throw new ArgumentException("NeuronId requires a valid BrainId.", nameof(brain)); }
        if (string.IsNullOrEmpty(type.Value)) { throw new ArgumentException("NeuronId requires a valid NeuronType.", nameof(type)); }
        if (string.IsNullOrEmpty(key.Value)) { throw new ArgumentException("NeuronId requires a valid NeuronKey.", nameof(key)); }
        Brain = brain;
        Type = type;
        Key = key;
    }

    public NeuronId(BrainId brain, string type, string key)
        : this(brain, new NeuronType(type), new NeuronKey(key))
    {
    }

    public BrainId Brain { get; }

    public NeuronType Type { get; }

    public NeuronKey Key { get; }

    public static NeuronId Parse(string text)
        => TryParse(text, out var id)
            ? id
            : throw new FormatException($"'{text}' is not a valid NeuronId. Expected 'brain/type/key'.");

    public static bool TryParse([NotNullWhen(true)] string? text, out NeuronId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        var firstSlash = text.IndexOf('/', StringComparison.Ordinal);
        if (firstSlash <= 0) { return false; }
        var secondSlash = text.IndexOf('/', firstSlash + 1);
        if (secondSlash <= firstSlash + 1 || secondSlash >= text.Length - 1) { return false; }

        if (!BrainId.TryParse(text[..firstSlash], out var brain)
            || !NeuronType.TryParse(text[(firstSlash + 1)..secondSlash], out var type)
            || !NeuronKey.TryParse(text[(secondSlash + 1)..], out var key))
        {
            return false;
        }

        id = new NeuronId(brain, type, key);
        return true;
    }

    public override string ToString() => Type.Value is null ? string.Empty : $"{Brain.Value}/{Type.Value}/{Key.Value}";
}

public sealed class NeuronIdJsonConverter : JsonConverter<NeuronId>
{
    public override NeuronId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return NeuronId.TryParse(text, out var id)
            ? id
            : throw new JsonException($"'{text}' is not a valid NeuronId.");
    }

    public override void Write(Utf8JsonWriter writer, NeuronId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
