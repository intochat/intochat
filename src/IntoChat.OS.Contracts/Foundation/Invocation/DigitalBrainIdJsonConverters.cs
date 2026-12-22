using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Invocation;

internal sealed class BrainIdJsonConverter : JsonConverter<BrainId>
{
    public static readonly BrainIdJsonConverter Instance = new();

    public override BrainId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return default;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString();
            return string.IsNullOrWhiteSpace(raw) ? default : (BrainId.TryParse(raw, null, out var parsed) ? parsed : new BrainId(raw));
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s)
            {
                return BrainId.TryParse(s, null, out var parsed) ? parsed : default;
            }

            return default;
        }

        throw new JsonException($"Unexpected token {reader.TokenType} when parsing BrainId.");
    }

    public override void Write(Utf8JsonWriter writer, BrainId value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}

internal sealed class NeuronIdJsonConverter : JsonConverter<NeuronId>
{
    public static readonly NeuronIdJsonConverter Instance = new();

    public override NeuronId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return default;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            var raw = reader.GetString();
            return string.IsNullOrWhiteSpace(raw) ? default : NeuronId.Parse(raw, null);
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            var brainStr = root.TryGetProperty("brain", out var bp)
                ? (bp.ValueKind == JsonValueKind.String ? bp.GetString() : (bp.ValueKind == JsonValueKind.Object && bp.TryGetProperty("value", out var bv) ? bv.GetString() : null))
                : null;
            var typeStr = root.TryGetProperty("type", out var tp) && tp.ValueKind == JsonValueKind.String ? tp.GetString() : null;
            var keyStr = root.TryGetProperty("key", out var kp) && kp.ValueKind == JsonValueKind.String ? kp.GetString() : null;
            if (!string.IsNullOrWhiteSpace(brainStr) && !string.IsNullOrWhiteSpace(typeStr) && !string.IsNullOrWhiteSpace(keyStr)
                && BrainId.TryParse(brainStr, null, out var brain))
            {
                return new NeuronId(brain, typeStr, keyStr);
            }

            return default;
        }

        throw new JsonException($"Unexpected token {reader.TokenType} when parsing NeuronId.");
    }

    public override void Write(Utf8JsonWriter writer, NeuronId value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}
