using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(NeuronTypeJsonConverter))]
public readonly record struct NeuronType
{
    public NeuronType(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("NeuronType must be 1-128 printable characters without '/' or control characters.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static NeuronType Parse(string text)
        => TryParse(text, out var type)
            ? type
            : throw new FormatException($"'{text}' is not a valid NeuronType.");

    public static bool TryParse([NotNullWhen(true)] string? text, out NeuronType type)
    {
        type = default;
        if (!IsValid(text)) { return false; }
        type = new NeuronType(text);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 128
           && !value.Any(static c => char.IsControl(c) || c == '/');

    public override string ToString() => Value ?? string.Empty;
}

public sealed class NeuronTypeJsonConverter : JsonConverter<NeuronType>
{
    public override NeuronType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return NeuronType.TryParse(text, out var type)
            ? type
            : throw new JsonException($"'{text}' is not a valid NeuronType.");
    }

    public override void Write(Utf8JsonWriter writer, NeuronType value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(NeuronKeyJsonConverter))]
public readonly record struct NeuronKey
{
    public NeuronKey(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("NeuronKey must be 1-256 printable characters without leading/trailing '/' or '//'.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static NeuronKey Parse(string text)
        => TryParse(text, out var key)
            ? key
            : throw new FormatException($"'{text}' is not a valid NeuronKey.");

    public static bool TryParse([NotNullWhen(true)] string? text, out NeuronKey key)
    {
        key = default;
        if (!IsValid(text)) { return false; }
        key = new NeuronKey(text);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 256
           && !value.StartsWith('/')
           && !value.EndsWith('/')
           && !value.Contains("//", StringComparison.Ordinal)
           && !value.Any(char.IsControl);

    public override string ToString() => Value ?? string.Empty;
}

public sealed class NeuronKeyJsonConverter : JsonConverter<NeuronKey>
{
    public override NeuronKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return NeuronKey.TryParse(text, out var key)
            ? key
            : throw new JsonException($"'{text}' is not a valid NeuronKey.");
    }

    public override void Write(Utf8JsonWriter writer, NeuronKey value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
