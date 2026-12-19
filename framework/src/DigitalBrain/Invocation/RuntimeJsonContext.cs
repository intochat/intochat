using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DigitalBrain.Invocation;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(RuntimeInvocation))]
[JsonSerializable(typeof(BrainEnvelope))]
[JsonSerializable(typeof(BrainPublicKeys))]
[JsonSerializable(typeof(FriendCodeBundle))]
[JsonSerializable(typeof(ResolveFriendCodeRequest))]
[JsonSerializable(typeof(ResolveFriendCodeResponse))]
[JsonSerializable(typeof(BrainKeyRotationProof))]
[JsonSerializable(typeof(RemoteViaProvenance))]
[JsonSerializable(typeof(RemoteInvocationRequest))]
[JsonSerializable(typeof(RemoteInvocationResponse))]
[JsonSerializable(typeof(Gap))]
[JsonSerializable(typeof(NeuronId))]
[JsonSerializable(typeof(DigitalBrain.Kernel.Subscription))]
[JsonSerializable(typeof(DigitalBrain.Kernel.Subscriptions))]
[JsonSerializable(typeof(DigitalBrain.UI.UiStyle))]
[JsonSerializable(typeof(string?[]))]
[JsonSerializable(typeof(byte[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(Guid))]
[JsonSerializable(typeof(DateTimeOffset))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonDocument))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(Dictionary<string, string?>))]
[JsonSerializable(typeof(object?[]))]
internal sealed partial class RuntimeJsonContext : JsonSerializerContext;

internal sealed class RuntimeTypeInfoResolver : IJsonTypeInfoResolver
{
    private IJsonTypeInfoResolver[] _registered = [];
    private IJsonTypeInfoResolver _combined = RuntimeJsonContext.Default;
    private static readonly ConcurrentDictionary<Type, IJsonTypeInfoResolver?> ReflectionCache = new();

    public void Register(IJsonTypeInfoResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        IJsonTypeInfoResolver[] current, next;
        do
        {
            current = Volatile.Read(ref _registered);
            if (Array.IndexOf(current, resolver) >= 0) { return; }
            next = [.. current, resolver];
        }
        while (Interlocked.CompareExchange(ref _registered, next, current) != current);
        Volatile.Write(ref _combined, JsonTypeInfoResolver.Combine([.. next, RuntimeJsonContext.Default]));
    }

    public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
    {
        if (Volatile.Read(ref _combined).GetTypeInfo(type, options) is { } info)
        {
            return info;
        }
        if (typeof(Task).IsAssignableFrom(type) || type == typeof(void))
        {
            return null;
        }
        return RuntimeFeature.IsDynamicCodeSupported ? GetReflectionTypeInfo(type, options) : null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported.")]
    private static JsonTypeInfo? GetReflectionTypeInfo(Type type, JsonSerializerOptions options)
    {
        var resolver = ReflectionCache.GetOrAdd(typeof(DefaultJsonTypeInfoResolver), static _ => new DefaultJsonTypeInfoResolver());
        return resolver?.GetTypeInfo(type, options);
    }

    public static byte[] SerializeAotBytes(object? value, Type type)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
        using var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = RuntimeProtocol.Json.Encoder, Indented = false, MaxDepth = RuntimeProtocol.Json.MaxDepth });
        WriteAotValue(writer, value, value?.GetType() ?? type, RuntimeProtocol.Json);
        writer.Flush();
        return buffer.WrittenSpan.ToArray();
    }

    public static void WriteAotValue(Utf8JsonWriter writer, object? value, Type type, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        var actualType = value.GetType();
        if (RuntimeProtocol.Json.TypeInfoResolver?.GetTypeInfo(actualType, options) is { } info && info.Converter is not null && !RuntimeFeature.IsDynamicCodeSupported)
        {
            JsonSerializer.Serialize(writer, value, info);
            return;
        }
        if (RuntimePrimitiveJson.TryWrite(writer, value, options))
        {
            return;
        }
        if (value is IDictionary dict)
        {
            WriteDictionary(writer, dict, options);
            return;
        }
        if (value is IEnumerable items && value is not string)
        {
            WriteEnumerable(writer, items, options);
            return;
        }
        throw new NotSupportedException($"Type '{actualType.FullName}' is not registered in RuntimeProtocol for Native AOT serialization.");
    }

    public static object? ReadAotValue(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) { return null; }
        if (((IJsonTypeInfoResolver)RuntimeJsonContext.Default).GetTypeInfo(type, options) is { } info)
        {
            return JsonSerializer.Deserialize(ref reader, info);
        }
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return ReadAotValue(ref reader, underlying, options);
        }
        if (RuntimePrimitiveJson.TryRead(ref reader, type, out var primitive))
        {
            return primitive;
        }
        if (type == typeof(object))
        {
            return ReadDynamicObject(ref reader, options);
        }
        if (typeof(IDictionary).IsAssignableFrom(type) || type == typeof(IReadOnlyDictionary<string, object?>))
        {
            return ReadStringObjectDictionary(ref reader, options);
        }
        throw new NotSupportedException($"Type '{type.FullName}' is not registered in RuntimeProtocol for Native AOT deserialization.");
    }

    public static object? DeserializeAotSpan(ReadOnlySpan<byte> utf8Json, Type type)
    {
        var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = RuntimeProtocol.Json.MaxDepth });
        reader.Read();
        return ReadAotValue(ref reader, type, RuntimeProtocol.Json);
    }

    public static object? DeserializeAotElement(JsonElement element, Type type)
    {
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) { return null; }
        if (type == typeof(JsonElement)) { return element; }
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer)) { element.WriteTo(writer); }
        return DeserializeAotSpan(buffer.WrittenSpan, type);
    }

    private static void WriteDictionary(Utf8JsonWriter writer, IDictionary dict, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (DictionaryEntry entry in dict)
        {
            writer.WritePropertyName(entry.Key.ToString() ?? string.Empty);
            WriteAotValue(writer, entry.Value, entry.Value?.GetType() ?? typeof(object), options);
        }
        writer.WriteEndObject();
    }

    private static void WriteEnumerable(Utf8JsonWriter writer, IEnumerable items, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in items)
        {
            WriteAotValue(writer, item, item?.GetType() ?? typeof(object), options);
        }
        writer.WriteEndArray();
    }

    private static object? ReadDynamicObject(ref Utf8JsonReader reader, JsonSerializerOptions options)
        => reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.True => true,
            JsonTokenType.False => false,
            JsonTokenType.Number => reader.TryGetInt64(out var i64) ? i64 : reader.GetDouble(),
            JsonTokenType.StartObject => ReadStringObjectDictionary(ref reader, options),
            JsonTokenType.StartArray => ReadObjectArray(ref reader, options),
            _ => JsonElement.ParseValue(ref reader),
        };

    private static Dictionary<string, object?> ReadStringObjectDictionary(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { throw new JsonException($"Expected StartObject, got {reader.TokenType}."); }
        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = reader.GetString()!;
            reader.Read();
            map[key] = ReadAotValue(ref reader, typeof(object), options);
        }
        return map;
    }

    private static object?[] ReadObjectArray(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var list = new List<object?>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            list.Add(ReadAotValue(ref reader, typeof(object), options));
        }
        return [.. list];
    }
}
