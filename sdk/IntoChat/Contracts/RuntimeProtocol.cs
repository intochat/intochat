using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace IntoChat.Invocation;

public static class RuntimeProtocol
{
    private static readonly Lock Gate = new();
    private static readonly List<IJsonTypeInfoResolver> Resolvers = [RuntimeJsonContext.Default];

    public static JsonSerializerOptions Json { get; private set; } = BuildOptions();

    public static void Register(IJsonTypeInfoResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        lock (Gate)
        {
            if (Resolvers.Contains(resolver)) { return; }
            Resolvers.Insert(0, resolver);
            Json = BuildOptions();
        }
    }

    public static void RegisterFallback(IJsonTypeInfoResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        lock (Gate)
        {
            if (Resolvers.Contains(resolver)) { return; }
            Resolvers.Add(resolver);
            Json = BuildOptions();
        }
    }

    public static JsonElement SerializeToElement(object? value, Type type)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = Json.Encoder, Indented = false, MaxDepth = Json.MaxDepth });
        SerializeToWriter(writer, value, type);
        writer.Flush();
        return JsonElement.Parse(buffer.WrittenSpan, new JsonDocumentOptions { MaxDepth = Json.MaxDepth });
    }

    public static JsonElement Shape(JsonElement[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Length == 0) { return default; }
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = Json.Encoder, Indented = false, MaxDepth = Json.MaxDepth }))
        {
            writer.WriteStartArray();
            foreach (var argument in arguments) { argument.WriteTo(writer); }
            writer.WriteEndArray();
        }

        return JsonElement.Parse(buffer.WrittenSpan, new JsonDocumentOptions { MaxDepth = Json.MaxDepth });
    }

    public static byte[] SerializeToUtf8Bytes<T>(T? value)
    {
        if (value is null)
        {
            return "null"u8.ToArray();
        }

        if (Json.TryGetTypeInfo<T>(out var typeInfo) && typeInfo is not null)
        {
            return JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        }

        return SerializeToUtf8Bytes(value, typeof(T));
    }

    public static T? Deserialize<T>(ReadOnlySpan<byte> utf8Json)
    {
        if (Json.TryGetTypeInfo<T>(out var typeInfo) && typeInfo is not null)
        {
            return JsonSerializer.Deserialize(utf8Json, typeInfo);
        }

        return (T?)Deserialize(utf8Json, typeof(T));
    }

    public static byte[] SerializeToUtf8Bytes(object? value, Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (value is null)
        {
            return "null"u8.ToArray();
        }

        return JsonSerializer.SerializeToUtf8Bytes(value, ResolveSerializationTypeInfo(value, type));
    }

    public static object? Deserialize(ReadOnlySpan<byte> utf8Json, Type type)
        => JsonSerializer.Deserialize(utf8Json, Json.GetTypeInfo(type));

    public static object? Deserialize(JsonElement element, Type type)
        => element.Deserialize(Json.GetTypeInfo(type));

    public static JsonSerializerOptions OptionsFor(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Json;
    }

    private static void SerializeToWriter(Utf8JsonWriter writer, object? value, Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value, ResolveSerializationTypeInfo(value, type));
    }

    private static JsonTypeInfo ResolveSerializationTypeInfo(object value, Type declaredType)
    {
        var declaredInfo = Json.GetTypeInfo(declaredType);
        var runtimeType = value.GetType();
        if (runtimeType == declaredType || IsPolymorphicContract(declaredType, declaredInfo))
        {
            return declaredInfo;
        }

        return Json.GetTypeInfo(runtimeType);
    }

    private static bool IsPolymorphicContract(Type type, JsonTypeInfo info)
        => info.PolymorphismOptions is { DerivedTypes.Count: > 0 }
            || type.IsDefined(typeof(JsonPolymorphicAttribute), inherit: false)
            || type.IsDefined(typeof(JsonDerivedTypeAttribute), inherit: false);

    private static JsonSerializerOptions BuildOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            MaxDepth = 128,
            Converters = { BrainIdJsonConverter.Instance, NeuronIdJsonConverter.Instance },
        };
        foreach (var resolver in Resolvers)
        {
            options.TypeInfoResolverChain.Add(resolver);
        }
        return options;
    }
}
