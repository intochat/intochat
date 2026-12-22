using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Engine;

public sealed class ParsableJsonConverter<T> : JsonConverter<T> where T : struct, IParsable<T>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException($"Expected a JSON string token for {typeof(T).Name}.");
        }

        var text = reader.GetString();
        return T.TryParse(text, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new JsonException($"'{text}' is not a valid {typeof(T).Name}.");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}
