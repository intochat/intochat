using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Serialization;

public sealed class ParsableStringJsonConverter<T> : JsonConverter<T>
    where T : IParsable<T>
{
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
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
        writer.WriteStringValue(value?.ToString() ?? string.Empty);
    }
}

public interface IScalarValue<TSelf, TPrimitive>
    where TSelf : struct, IScalarValue<TSelf, TPrimitive>
    where TPrimitive : struct, INumber<TPrimitive>
{
    TPrimitive Value { get; }

    static abstract TSelf CreateChecked(TPrimitive value);
}

public sealed class SingleScalarJsonConverter<T> : JsonConverter<T>
    where T : struct, IScalarValue<T, float>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number)
        {
            throw new JsonException($"Expected a JSON number token for {typeof(T).Name}.");
        }

        try
        {
            return T.CreateChecked(reader.GetSingle());
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException($"Numeric value is out of domain bounds for {typeof(T).Name}.", ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Value);
    }
}

public sealed class Int64ScalarJsonConverter<T> : JsonConverter<T>
    where T : struct, IScalarValue<T, long>
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number)
        {
            throw new JsonException($"Expected a JSON integer token for {typeof(T).Name}.");
        }

        try
        {
            return T.CreateChecked(reader.GetInt64());
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException($"Integer value is out of domain bounds for {typeof(T).Name}.", ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Value);
    }
}
