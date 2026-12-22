using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Engine;

public sealed class KnowledgeIdJsonConverter : JsonConverter<KnowledgeId>
{
    public override KnowledgeId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected a JSON string token for KnowledgeId.");
        }

        var text = reader.GetString();
        return KnowledgeId.TryParse(text, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new JsonException($"'{text}' is not a valid KnowledgeId.");
    }

    public override void Write(Utf8JsonWriter writer, KnowledgeId value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(KnowledgeIdJsonConverter))]
public readonly record struct KnowledgeId : IParsable<KnowledgeId>
{
    public KnowledgeId(string value)
    {
        if (!IsValid(value)) { throw new ArgumentException("Invalid KnowledgeId.", nameof(value)); }
        Value = value;
    }

    public string Value { get; }

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrEmpty(Value);

    public static bool IsValid([NotNullWhen(true)] string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 160) { return false; }
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsControl(value[i])) { return false; }
        }

        return true;
    }

    public static KnowledgeId Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var id) ? id : throw new FormatException($"'{s}' is not a valid KnowledgeId.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out KnowledgeId result)
    {
        result = default;
        if (!IsValid(s)) { return false; }
        result = new KnowledgeId(s);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}
