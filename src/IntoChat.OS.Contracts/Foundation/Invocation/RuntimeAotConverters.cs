using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DigitalBrain.Invocation;

internal interface IAotJsonConverter
{
    object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options);
    void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options);
}

[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "AOT converter types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "AOT converter types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "AOT converter types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "AOT converter types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "AOT converter types are rooted at compile time by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "AOT converter types are rooted at compile time by AotPreservationGenerator.")]
internal static class RuntimeAotConverters
{
    private static readonly ConcurrentDictionary<Type, IAotJsonConverter> Cache = new();

    public static IAotJsonConverter Get(Type type) => Cache.GetOrAdd(type, Create);

    public static JsonTypeInfo? CreateFallbackTypeInfo(Type type, JsonSerializerOptions options)
    {
        if (type.IsValueType) { return null; }
        var method = typeof(RuntimeAotConverters).GetMethod(nameof(CreateTypedFallback), BindingFlags.NonPublic | BindingFlags.Static)!;
        return (JsonTypeInfo)method.MakeGenericMethod(type).Invoke(null, [options])!;
    }

    private static JsonTypeInfo<T> CreateTypedFallback<T>(JsonSerializerOptions options) =>
        JsonMetadataServices.CreateValueInfo<T>(options, new AotJsonConverterBridge<T>());

    private static IAotJsonConverter Create(Type type)
    {
        if (type.GetCustomAttribute<JsonConverterAttribute>() is { ConverterType: { } converterType })
        {
            return CreateCustomAdapter(type, converterType);
        }
        if (Nullable.GetUnderlyingType(type) is { } underlying) { return new AotNullableJsonConverter(underlying); }
        if (typeof(IUnion).IsAssignableFrom(type) && type.IsDefined(typeof(UnionAttribute), inherit: false)) { return new AotUnionJsonConverter(type); }
        if (type.IsEnum) { return new AotEnumJsonConverter(type); }
        if (type.IsArray) { return new AotArrayJsonConverter(type.GetElementType()!); }
        if (TryGetStringDictionaryValueType(type, out var valueType)) { return new AotStringDictionaryJsonConverter(valueType); }
        if (type != typeof(string) && TryGetEnumerableElementType(type, out var elementType)) { return new AotEnumerableJsonConverter(type, elementType); }
        return new RuntimeAotObjectConverter(type);
    }

    private static IAotJsonConverter CreateCustomAdapter(Type targetType, Type converterType)
    {
        var method = typeof(RuntimeAotConverters).GetMethod(nameof(CreateTypedCustomAdapter), BindingFlags.NonPublic | BindingFlags.Static)!;
        return (IAotJsonConverter)method.MakeGenericMethod(targetType).Invoke(null, [converterType])!;
    }

    private static AotCustomConverterAdapter<T> CreateTypedCustomAdapter<T>(Type converterType) => new(converterType);

    private static bool TryGetStringDictionaryValueType(Type type, out Type valueType)
    {
        foreach (var iface in GetSelfAndInterfaces(type))
        {
            if (iface.IsGenericType)
            {
                var def = iface.GetGenericTypeDefinition();
                if ((def == typeof(IDictionary<,>) || def == typeof(IReadOnlyDictionary<,>)) && iface.GetGenericArguments()[0] == typeof(string))
                {
                    valueType = iface.GetGenericArguments()[1];
                    return true;
                }
            }
        }
        valueType = typeof(object);
        return false;
    }

    private static bool TryGetEnumerableElementType(Type type, out Type elementType)
    {
        foreach (var iface in GetSelfAndInterfaces(type))
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                elementType = iface.GetGenericArguments()[0];
                return true;
            }
        }
        elementType = typeof(object);
        return false;
    }

    private static IEnumerable<Type> GetSelfAndInterfaces(Type type)
    {
        yield return type;
        foreach (var iface in type.GetInterfaces()) { yield return iface; }
    }
}

internal sealed class AotJsonConverterBridge<T> : JsonConverter<T>
{
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        (T?)RuntimeTypeInfoResolver.ReadAotValue(ref reader, typeToConvert, options);

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        RuntimeTypeInfoResolver.WriteAotValue(writer, value, typeof(T), options);
}

internal sealed class AotNullableJsonConverter(Type underlying) : IAotJsonConverter
{
    public object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null ? null : RuntimeTypeInfoResolver.ReadAotValue(ref reader, underlying, options);

    public void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
        RuntimeTypeInfoResolver.WriteAotValue(writer, value, underlying, options);
}

[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Union cases are preserved by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Union cases are preserved by AotPreservationGenerator.")]
internal sealed class AotUnionJsonConverter(Type unionType) : IAotJsonConverter
{
    private readonly Dictionary<string, ConstructorInfo> _cases = unionType.GetConstructors()
        .Where(static c => c.GetParameters().Length == 1)
        .ToDictionary(static c => c.GetParameters()[0].ParameterType.Name, StringComparer.Ordinal);

    public object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var node = JsonNode.Parse(ref reader)?.AsObject() ?? throw new JsonException($"{type.Name}: null is not a case.");
        var name = node["$case"]?.GetValue<string>() ?? throw new JsonException($"{type.Name}: missing $case.");
        if (!_cases.TryGetValue(name, out var ctor)) { throw new JsonException($"{type.Name}: unknown case {name}."); }
        node.Remove("$case");
        var buf = new System.Buffers.ArrayBufferWriter<byte>(128);
        using (var w = new Utf8JsonWriter(buf)) { node.WriteTo(w); }
        return ctor.Invoke([RuntimeTypeInfoResolver.DeserializeAotSpan(buf.WrittenSpan, ctor.GetParameters()[0].ParameterType)]);
    }

    public void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        var payload = ((IUnion)value).Value ?? throw new JsonException($"{value.GetType().Name}: uninitialized union.");
        var payloadType = payload.GetType();
        var bytes = RuntimeTypeInfoResolver.SerializeAotBytes(payload, payloadType);
        var obj = JsonNode.Parse(bytes)?.AsObject() ?? throw new JsonException($"{payloadType.Name}: case must serialize to a JSON object.");
        obj["$case"] = payloadType.Name;
        obj.WriteTo(writer);
    }
}

[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Enum fields are preserved by AotPreservationGenerator.")]
internal sealed class AotEnumJsonConverter : IAotJsonConverter
{
    private readonly Dictionary<string, object> _byName = new(StringComparer.OrdinalIgnoreCase);

    public AotEnumJsonConverter(Type enumType)
    {
        foreach (var field in enumType.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var val = field.GetValue(null)!;
            var name = field.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name ?? field.Name;
            _byName[name] = val;
            _byName[field.Name] = val;
        }
    }

    public object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => _byName.TryGetValue(reader.GetString() ?? string.Empty, out var val) ? val : Enum.Parse(type, reader.GetString()!, ignoreCase: true),
        JsonTokenType.Number => Enum.ToObject(type, reader.GetInt64()),
        _ => throw new JsonException($"Unexpected token {reader.TokenType} for enum {type.Name}."),
    };

    public void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
}

[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Array element types are preserved by AotPreservationGenerator.")]
internal sealed class AotArrayJsonConverter(Type elementType) : IAotJsonConverter
{
    public object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) { throw new JsonException($"Expected array for {type.Name}."); }
        var list = new List<object?>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) { list.Add(RuntimeTypeInfoResolver.ReadAotValue(ref reader, elementType, options)); }
        var array = Array.CreateInstance(elementType, list.Count);
        for (var i = 0; i < list.Count; i++) { array.SetValue(list[i], i); }
        return array;
    }

    public void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in (Array)value) { RuntimeTypeInfoResolver.WriteAotValue(writer, item, item?.GetType() ?? elementType, options); }
        writer.WriteEndArray();
    }
}

[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Collection types are preserved by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Collection types are preserved by AotPreservationGenerator.")]
internal sealed class AotEnumerableJsonConverter(Type targetType, Type elementType) : IAotJsonConverter
{
    public object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var array = (Array)new AotArrayJsonConverter(elementType).Read(ref reader, elementType.MakeArrayType(), options)!;
        if (targetType.IsAssignableFrom(array.GetType())) { return array; }
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType))!;
        foreach (var item in array) { list.Add(item); }
        return list;
    }

    public void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in (IEnumerable)value) { RuntimeTypeInfoResolver.WriteAotValue(writer, item, item?.GetType() ?? elementType, options); }
        writer.WriteEndArray();
    }
}

[UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Dictionary types are preserved by AotPreservationGenerator.")]
[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dictionary types are preserved by AotPreservationGenerator.")]
internal sealed class AotStringDictionaryJsonConverter(Type valueType) : IAotJsonConverter
{
    public object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { throw new JsonException($"Expected object for {type.Name}."); }
        var dict = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(string), valueType))!;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = reader.GetString()!;
            reader.Read();
            dict[key] = RuntimeTypeInfoResolver.ReadAotValue(ref reader, valueType, options);
        }
        return dict;
    }

    public void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (DictionaryEntry entry in (IDictionary)value)
        {
            writer.WritePropertyName(entry.Key.ToString() ?? string.Empty);
            RuntimeTypeInfoResolver.WriteAotValue(writer, entry.Value, entry.Value?.GetType() ?? valueType, options);
        }
        writer.WriteEndObject();
    }
}

