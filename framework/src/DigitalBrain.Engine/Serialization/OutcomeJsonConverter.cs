using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Engine;

public sealed class OutcomeJsonConverter : JsonConverter<Outcome>
{
    public override Outcome Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.Number
            ? new Outcome(reader.GetSingle())
            : throw new JsonException("Expected JSON number for Outcome.");

    public override void Write(Utf8JsonWriter writer, Outcome value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Valence);
    }
}
