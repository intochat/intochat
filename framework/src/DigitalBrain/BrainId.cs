using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain;

[JsonConverter(typeof(BrainIdJsonConverter))]
public readonly record struct BrainId
{
    private static readonly SearchValues<char> DisallowedChars = SearchValues.Create("!?*<>|\"/\\:");

    public BrainId(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("BrainId must be 1-200 printable characters without '/', '\\', or ':'.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static BrainId Parse(string text)
        => TryParse(text, out var id) ? id : throw new FormatException($"'{text}' is not a valid BrainId.");

    public static bool TryParse([NotNullWhen(true)] string? text, out BrainId id)
    {
        id = default;
        if (!IsValid(text)) { return false; }
        id = new BrainId(text);
        return true;
    }

    public static bool IsValid([NotNullWhen(true)] string? value)
        => !string.IsNullOrWhiteSpace(value)
           && value.Length <= 200
           && !value.AsSpan().ContainsAny(DisallowedChars)
           && !value.Any(char.IsControl);

    public override string ToString() => Value ?? string.Empty;
}

public sealed class BrainIdJsonConverter : JsonConverter<BrainId>
{
    public override BrainId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return BrainId.TryParse(text, out var id)
            ? id
            : throw new JsonException($"'{text}' is not a valid BrainId.");
    }

    public override void Write(Utf8JsonWriter writer, BrainId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
