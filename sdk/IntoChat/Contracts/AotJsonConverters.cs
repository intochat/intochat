using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace IntoChat.Invocation;

public static class AotJsonConverters
{
    public static JsonTypeInfo<T> Value<T>(JsonSerializerOptions options, JsonConverter<T> converter)
        => JsonMetadataServices.CreateValueInfo<T>(options, converter);

    public static JsonTypeInfo<TEnum> Enum<TEnum>(JsonSerializerOptions options) where TEnum : struct, Enum
        => JsonMetadataServices.CreateValueInfo<TEnum>(options, JsonMetadataServices.GetEnumConverter<TEnum>(options));

    public static JsonTypeInfo<TEnum> StringEnum<TEnum>(JsonSerializerOptions options) where TEnum : struct, Enum
        => JsonMetadataServices.CreateValueInfo<TEnum>(options, new JsonStringEnumConverter<TEnum>());

    public static JsonTypeInfo<T?> Nullable<T>(JsonSerializerOptions options) where T : struct
        => JsonMetadataServices.CreateValueInfo<T?>(options, JsonMetadataServices.GetNullableConverter<T>(options));

    public static JsonTypeInfo<T[]> Array<T>(JsonSerializerOptions options)
        => JsonMetadataServices.CreateValueInfo<T[]>(options, new ArrayJsonConverter<T>());

    public static JsonTypeInfo<List<T>> List<T>(JsonSerializerOptions options)
        => JsonMetadataServices.CreateValueInfo<List<T>>(options, new ListJsonConverter<T>());

    public static JsonTypeInfo<IReadOnlyList<T>> ReadOnlyList<T>(JsonSerializerOptions options)
        => JsonMetadataServices.CreateValueInfo<IReadOnlyList<T>>(options, new ReadOnlyListJsonConverter<T>());

    public static JsonTypeInfo<Dictionary<string, T>> StringDict<T>(JsonSerializerOptions options)
        => JsonMetadataServices.CreateValueInfo<Dictionary<string, T>>(options, new StringDictJsonConverter<T>());

    public static JsonTypeInfo<IReadOnlyDictionary<string, T>> ReadOnlyStringDict<T>(JsonSerializerOptions options)
        => JsonMetadataServices.CreateValueInfo<IReadOnlyDictionary<string, T>>(options, new ReadOnlyStringDictJsonConverter<T>());

    public static void WriteProp<T>(Utf8JsonWriter writer, string propertyName, T value, JsonSerializerOptions options, bool useExactName = false)
    {
        var name = useExactName ? propertyName : options.PropertyNamingPolicy?.ConvertName(propertyName) ?? propertyName;
        writer.WritePropertyName(name);
        JsonSerializer.Serialize(writer, value, (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T)));
    }

    public static bool TryGetProp(JsonElement root, string propertyName, JsonSerializerOptions options, out JsonElement element)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            element = default;
            return false;
        }

        var converted = options.PropertyNamingPolicy?.ConvertName(propertyName) ?? propertyName;
        if (root.TryGetProperty(converted, out element) || root.TryGetProperty(propertyName, out element))
        {
            return true;
        }

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(prop.Name, converted, StringComparison.OrdinalIgnoreCase))
            {
                element = prop.Value;
                return true;
            }
        }

        element = default;
        return false;
    }

    public static T ReadPropOrDefault<T>(JsonElement root, string propertyName, JsonSerializerOptions options, T defaultValue)
    {
        if (!TryGetProp(root, propertyName, options, out var element))
        {
            return defaultValue;
        }

        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return default!;
        }

        return element.Deserialize((JsonTypeInfo<T>)options.GetTypeInfo(typeof(T)))!;
    }

    private sealed class ArrayJsonConverter<T> : JsonConverter<T[]>
    {
        public override T[]? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) { return null; }
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { return []; }
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            var list = new List<T>(doc.RootElement.GetArrayLength());
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                list.Add(item.Deserialize(elemInfo)!);
            }
            return [.. list];
        }

        public override void Write(Utf8JsonWriter writer, T[] value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            foreach (var item in value)
            {
                JsonSerializer.Serialize(writer, item, elemInfo);
            }
            writer.WriteEndArray();
        }
    }

    private sealed class ListJsonConverter<T> : JsonConverter<List<T>>
    {
        public override List<T>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) { return null; }
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { return []; }
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            var list = new List<T>(doc.RootElement.GetArrayLength());
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                list.Add(item.Deserialize(elemInfo)!);
            }
            return list;
        }

        public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            foreach (var item in value)
            {
                JsonSerializer.Serialize(writer, item, elemInfo);
            }
            writer.WriteEndArray();
        }
    }

    private sealed class ReadOnlyListJsonConverter<T> : JsonConverter<IReadOnlyList<T>>
    {
        public override IReadOnlyList<T>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) { return null; }
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { return []; }
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            var list = new List<T>(doc.RootElement.GetArrayLength());
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                list.Add(item.Deserialize(elemInfo)!);
            }
            return list;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<T> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            foreach (var item in value)
            {
                JsonSerializer.Serialize(writer, item, elemInfo);
            }
            writer.WriteEndArray();
        }
    }

    private sealed class StringDictJsonConverter<T> : JsonConverter<Dictionary<string, T>>
    {
        public override Dictionary<string, T>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) { return null; }
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return []; }
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            var dict = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.Deserialize(elemInfo)!;
            }
            return dict;
        }

        public override void Write(Utf8JsonWriter writer, Dictionary<string, T> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            foreach (var pair in value)
            {
                writer.WritePropertyName(pair.Key);
                JsonSerializer.Serialize(writer, pair.Value, elemInfo);
            }
            writer.WriteEndObject();
        }
    }

    private sealed class ReadOnlyStringDictJsonConverter<T> : JsonConverter<IReadOnlyDictionary<string, T>>
    {
        public override IReadOnlyDictionary<string, T>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) { return null; }
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return new Dictionary<string, T>(StringComparer.Ordinal); }
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            var dict = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.Deserialize(elemInfo)!;
            }
            return dict;
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<string, T> value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            var elemInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
            foreach (var pair in value)
            {
                writer.WritePropertyName(pair.Key);
                JsonSerializer.Serialize(writer, pair.Value, elemInfo);
            }
            writer.WriteEndObject();
        }
    }
}
