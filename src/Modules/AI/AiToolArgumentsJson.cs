using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IntoChat.OS.Modules.AI;

internal static class AiToolArgumentsJson
{
    public static string SerializeObjectMap(IEnumerable<KeyValuePair<string, object?>>? payload, bool camelCaseKeys = false)
    {
        if (payload is null)
        {
            return "{}";
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var (key, val) in payload)
            {
                var propName = camelCaseKeys && key.Length > 0 && char.IsUpper(key[0])
                    ? JsonNamingPolicy.CamelCase.ConvertName(key)
                    : key;
                writer.WritePropertyName(propName);
                WriteDynamicValue(writer, val);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static Dictionary<string, object?>? DeserializeObjectMap(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            map[prop.Name] = ReadDynamicElement(prop.Value);
        }

        return map;
    }

    private static object? ReadDynamicElement(JsonElement elem) => elem.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => elem.GetString(),
        JsonValueKind.Number => elem.TryGetInt64(out var l) ? (l is >= int.MinValue and <= int.MaxValue ? (int)l : l) : elem.GetDouble(),
        _ => elem.Clone(),
    };

    private static void WriteDynamicValue(Utf8JsonWriter writer, object? val)
    {
        switch (val)
        {
            case null: writer.WriteNullValue(); break;
            case string s: writer.WriteStringValue(s); break;
            case bool b: writer.WriteBooleanValue(b); break;
            case int i: writer.WriteNumberValue(i); break;
            case long l: writer.WriteNumberValue(l); break;
            case short s: writer.WriteNumberValue(s); break;
            case byte b: writer.WriteNumberValue(b); break;
            case float f: WriteFloat(writer, f); break;
            case double d: WriteDouble(writer, d); break;
            case decimal m: writer.WriteNumberValue(m); break;
            case Guid g: writer.WriteStringValue(g); break;
            case DateTimeOffset dto: writer.WriteStringValue(dto); break;
            case DateTime dt: writer.WriteStringValue(dt); break;
            case Enum e: writer.WriteStringValue(e.ToString()); break;
            case JsonElement elem: elem.WriteTo(writer); break;
            case JsonNode node: node.WriteTo(writer); break;
            case IReadOnlyDictionary<string, object?> roDict: WriteReadOnlyDictionary(writer, roDict); break;
            case IDictionary dict: WriteDictionary(writer, dict); break;
            case IEnumerable seq: WriteSequence(writer, seq); break;
            default: writer.WriteStringValue(Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty); break;
        }
    }

    private static void WriteFloat(Utf8JsonWriter writer, float f)
    {
        if (float.IsFinite(f)) { writer.WriteNumberValue(f); }
        else { writer.WriteStringValue(f.ToString(CultureInfo.InvariantCulture)); }
    }

    private static void WriteDouble(Utf8JsonWriter writer, double d)
    {
        if (double.IsFinite(d)) { writer.WriteNumberValue(d); }
        else { writer.WriteStringValue(d.ToString(CultureInfo.InvariantCulture)); }
    }

    private static void WriteReadOnlyDictionary(Utf8JsonWriter writer, IReadOnlyDictionary<string, object?> roDict)
    {
        writer.WriteStartObject();
        foreach (var (k, v) in roDict)
        {
            writer.WritePropertyName(k);
            WriteDynamicValue(writer, v);
        }

        writer.WriteEndObject();
    }

    private static void WriteDictionary(Utf8JsonWriter writer, IDictionary dict)
    {
        writer.WriteStartObject();
        foreach (DictionaryEntry entry in dict)
        {
            writer.WritePropertyName(Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty);
            WriteDynamicValue(writer, entry.Value);
        }

        writer.WriteEndObject();
    }

    private static void WriteSequence(Utf8JsonWriter writer, IEnumerable seq)
    {
        writer.WriteStartArray();
        foreach (var item in seq)
        {
            WriteDynamicValue(writer, item);
        }

        writer.WriteEndArray();
    }
}
