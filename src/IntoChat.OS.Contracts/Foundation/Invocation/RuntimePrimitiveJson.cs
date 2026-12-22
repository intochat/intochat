using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DigitalBrain.Invocation;

internal static class RuntimePrimitiveJson
{
    public static bool TryWrite(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case byte[] bytes: writer.WriteBase64StringValue(bytes); return true;
            case string s: writer.WriteStringValue(s); return true;
            case bool b: writer.WriteBooleanValue(b); return true;
            case int i32: writer.WriteNumberValue(i32); return true;
            case long i64: writer.WriteNumberValue(i64); return true;
            case double f64: writer.WriteNumberValue(f64); return true;
            case float f32: writer.WriteNumberValue(f32); return true;
            case decimal dec: writer.WriteNumberValue(dec); return true;
            case uint u32: writer.WriteNumberValue(u32); return true;
            case ulong u64: writer.WriteNumberValue(u64); return true;
            case short i16: writer.WriteNumberValue(i16); return true;
            case ushort u16: writer.WriteNumberValue(u16); return true;
            case byte u8: writer.WriteNumberValue(u8); return true;
            case sbyte i8: writer.WriteNumberValue(i8); return true;
            case char ch: writer.WriteStringValue(ch.ToString()); return true;
            default: return TryWriteTemporalOrStructured(writer, value, options);
        }
    }

    private static bool TryWriteTemporalOrStructured(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        switch (value)
        {
            case Guid g: writer.WriteStringValue(g); return true;
            case DateTimeOffset dto: writer.WriteStringValue(dto); return true;
            case DateTime dt: writer.WriteStringValue(dt); return true;
            case DateOnly dOnly: writer.WriteStringValue(dOnly.ToString("O", CultureInfo.InvariantCulture)); return true;
            case TimeOnly tOnly: writer.WriteStringValue(tOnly.ToString("O", CultureInfo.InvariantCulture)); return true;
            case TimeSpan ts: writer.WriteStringValue(ts.ToString("c", CultureInfo.InvariantCulture)); return true;
            case Uri uri: writer.WriteStringValue(uri.OriginalString); return true;
            case Version ver: writer.WriteStringValue(ver.ToString()); return true;
            case JsonElement el: el.WriteTo(writer); return true;
            case JsonDocument doc: doc.WriteTo(writer); return true;
            case JsonNode node: node.WriteTo(writer, options); return true;
            default: return false;
        }
    }

    public static bool TryRead(ref Utf8JsonReader reader, Type type, out object? value)
    {
        if (type == typeof(byte[])) { value = ReadBytes(ref reader); return true; }
        if (TryReadScalar(ref reader, type, out value)) { return true; }
        if (TryReadTemporalOrStructured(ref reader, type, out value)) { return true; }
        value = null;
        return false;
    }

    private static bool TryReadScalar(ref Utf8JsonReader reader, Type type, out object? value)
    {
        value = type switch
        {
            _ when type == typeof(string) => reader.GetString(),
            _ when type == typeof(bool) => reader.GetBoolean(),
            _ when type == typeof(int) => reader.GetInt32(),
            _ when type == typeof(long) => reader.GetInt64(),
            _ when type == typeof(double) => reader.GetDouble(),
            _ when type == typeof(float) => reader.GetSingle(),
            _ when type == typeof(decimal) => reader.GetDecimal(),
            _ when type == typeof(uint) => reader.GetUInt32(),
            _ when type == typeof(ulong) => reader.GetUInt64(),
            _ when type == typeof(short) => reader.GetInt16(),
            _ when type == typeof(ushort) => reader.GetUInt16(),
            _ when type == typeof(byte) => reader.GetByte(),
            _ when type == typeof(sbyte) => reader.GetSByte(),
            _ when type == typeof(char) => reader.GetString() is { Length: > 0 } s ? s[0] : '\0',
            _ => null,
        };
        return value is not null || type == typeof(string);
    }

    private static bool TryReadTemporalOrStructured(ref Utf8JsonReader reader, Type type, out object? value)
    {
        value = type switch
        {
            _ when type == typeof(Guid) => reader.GetGuid(),
            _ when type == typeof(DateTimeOffset) => reader.GetDateTimeOffset(),
            _ when type == typeof(DateTime) => reader.GetDateTime(),
            _ when type == typeof(DateOnly) => DateOnly.Parse(reader.GetString()!, CultureInfo.InvariantCulture),
            _ when type == typeof(TimeOnly) => TimeOnly.Parse(reader.GetString()!, CultureInfo.InvariantCulture),
            _ when type == typeof(TimeSpan) => TimeSpan.Parse(reader.GetString()!, CultureInfo.InvariantCulture),
            _ when type == typeof(Uri) => reader.GetString() is { } u ? new Uri(u, UriKind.RelativeOrAbsolute) : null,
            _ when type == typeof(Version) => reader.GetString() is { } v ? Version.Parse(v) : null,
            _ when type == typeof(JsonElement) => JsonElement.ParseValue(ref reader),
            _ when type == typeof(JsonDocument) => JsonDocument.ParseValue(ref reader),
            _ when typeof(JsonNode).IsAssignableFrom(type) => JsonNode.Parse(ref reader),
            _ => MissingSentinel.Instance,
        };
        if (ReferenceEquals(value, MissingSentinel.Instance))
        {
            value = null;
            return false;
        }
        return true;
    }

    private static byte[] ReadBytes(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.String) { return reader.GetBytesFromBase64(); }
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException($"Cannot read byte[] from token {reader.TokenType}.");
        }
        var list = new List<byte>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            list.Add(reader.GetByte());
        }
        return [.. list];
    }

    private sealed class MissingSentinel
    {
        public static readonly MissingSentinel Instance = new();
    }
}
