using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(NeuronIdJsonConverter))]
public readonly record struct NeuronId
{
    public NeuronId(BrainId brain, string type, string key)
    {
        if (string.IsNullOrEmpty(brain.Value)) { throw new ArgumentException("NeuronId requires a valid BrainId.", nameof(brain)); }
        if (!IsValidTypeSegment(type)) { throw new ArgumentException("Neuron type must be non-empty and contain no '/' or control characters.", nameof(type)); }
        if (!IsValidKeySegment(key)) { throw new ArgumentException("Neuron key must be non-empty and contain no control characters.", nameof(key)); }
        Brain = brain;
        Type = type;
        Key = key;
    }

    public BrainId Brain { get; }

    public string Type { get; }

    public string Key { get; }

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

        var brainText = text[..firstSlash];
        var typeText = text[(firstSlash + 1)..secondSlash];
        var keyText = text[(secondSlash + 1)..];
        if (!BrainId.TryParse(brainText, out var brain) || !IsValidTypeSegment(typeText) || !IsValidKeySegment(keyText))
        {
            return false;
        }

        id = new NeuronId(brain, typeText, keyText);
        return true;
    }

    public override string ToString() => Type is null ? string.Empty : $"{Brain.Value}/{Type}/{Key}";

    private static bool IsValidTypeSegment([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value) && !value.Any(static c => char.IsControl(c) || c == '/');

    private static bool IsValidKeySegment([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && !value.StartsWith('/')
           && !value.EndsWith('/')
           && !value.Contains("//", StringComparison.Ordinal)
           && !value.Any(char.IsControl);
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
