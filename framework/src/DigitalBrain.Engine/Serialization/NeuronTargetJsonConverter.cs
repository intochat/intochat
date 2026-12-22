using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Engine;

public sealed class NeuronTargetJsonConverter : JsonConverter<NeuronTarget>
{
    public override NeuronTarget Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { throw new JsonException("Expected a JSON object for NeuronTarget."); }
        string? type = null;
        string? key = null;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) { continue; }
            var name = reader.GetString();
            _ = reader.Read();
            if (string.Equals(name, "type", StringComparison.OrdinalIgnoreCase)) { type = reader.GetString(); }
            else if (string.Equals(name, "key", StringComparison.OrdinalIgnoreCase)) { key = reader.GetString(); }
            else { reader.Skip(); }
        }

        return new NeuronTarget(type, key);
    }

    public override void Write(Utf8JsonWriter writer, NeuronTarget value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        if (value.Type is not null) { writer.WriteString("type", value.Type); }
        if (value.Key is not null) { writer.WriteString("key", value.Key); }
        writer.WriteEndObject();
    }
}
