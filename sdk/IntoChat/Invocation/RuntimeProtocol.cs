using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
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

    public static void Forget(AssemblyLoadContext context) => ArgumentNullException.ThrowIfNull(context);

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
            || type.IsDefined(typeof(JsonDerivedTypeAttribute), inherit: false)
            || (typeof(IUnion).IsAssignableFrom(type) && type.IsDefined(typeof(UnionAttribute), inherit: false));

    private static JsonSerializerOptions BuildOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            MaxDepth = 128,
            Converters = { BrainIdJsonConverter.Instance, NeuronIdJsonConverter.Instance, new UnionJsonConverterFactory() },
        };
        foreach (var resolver in Resolvers)
        {
            options.TypeInfoResolverChain.Add(resolver);
        }
        if (RuntimeFeature.IsDynamicCodeSupported)
        {
            AddDynamicResolver(options);
        }
        return options;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Only invoked when RuntimeFeature.IsDynamicCodeSupported is true.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Only invoked when RuntimeFeature.IsDynamicCodeSupported is true.")]
    private static void AddDynamicResolver(JsonSerializerOptions options)
        => options.TypeInfoResolverChain.Add(new DefaultJsonTypeInfoResolver());
}
