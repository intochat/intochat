using System.Collections.Concurrent;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DigitalBrain.Invocation;

public static class RuntimeProtocol
{
    private static readonly RuntimeTypeInfoResolver Resolver = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 128,
        TypeInfoResolver = Resolver,
        Converters = { BrainIdJsonConverter.Instance, NeuronIdJsonConverter.Instance, new UnionJsonConverterFactory() },
    };

    public static void Register(IJsonTypeInfoResolver resolver) => Resolver.Register(resolver);

    public static JsonElement SerializeToElement(object? value, Type type)
        => PooledJson.Encode(value, type);

    public static JsonElement Shape(JsonElement[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Length == 0) { return default; }
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
        using (var writer = new System.Text.Json.Utf8JsonWriter(buffer, new System.Text.Json.JsonWriterOptions { Encoder = Json.Encoder, Indented = false, MaxDepth = Json.MaxDepth }))
        {
            writer.WriteStartArray();
            foreach (var argument in arguments) { argument.WriteTo(writer); }
            writer.WriteEndArray();
        }

        return JsonElement.Parse(buffer.WrittenSpan, new JsonDocumentOptions { MaxDepth = Json.MaxDepth });
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.SerializeAotBytes.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.SerializeAotBytes.")]
    public static byte[] SerializeToUtf8Bytes(object? value, Type type)
        => !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported
            ? RuntimeTypeInfoResolver.SerializeAotBytes(value, type)
            : JsonSerializer.SerializeToUtf8Bytes(value, type, OptionsFor(value?.GetType() ?? type));

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.DeserializeAotSpan.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.DeserializeAotSpan.")]
    public static object? Deserialize(ReadOnlySpan<byte> utf8Json, Type type)
        => !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported
            ? RuntimeTypeInfoResolver.DeserializeAotSpan(utf8Json, type)
            : JsonSerializer.Deserialize(utf8Json, type, OptionsFor(type));

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.DeserializeAotElement.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.DeserializeAotElement.")]
    public static object? Deserialize(JsonElement element, Type type)
        => !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported
            ? RuntimeTypeInfoResolver.DeserializeAotElement(element, type)
            : element.Deserialize(type, OptionsFor(type));

    private static readonly ConcurrentDictionary<AssemblyLoadContext, JsonSerializerOptions> PerContext = new();

    public static JsonSerializerOptions OptionsFor(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.IsCollectible || CollectibleContextOf(type) is not { } context) { return Json; }
        return PerContext.GetOrAdd(context, static _ => new JsonSerializerOptions(Json) { TypeInfoResolver = new CollectibleTypeInfoResolver(Resolver) });
    }

    public static void Forget(AssemblyLoadContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ = PerContext.TryRemove(context, out _);
    }

    private static AssemblyLoadContext? CollectibleContextOf(Type type)
    {
        if (type.Assembly.IsCollectible) { return AssemblyLoadContext.GetLoadContext(type.Assembly); }
        if (type.HasElementType && CollectibleContextOf(type.GetElementType()!) is { } element) { return element; }
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                if (CollectibleContextOf(argument) is { } found) { return found; }
            }
        }
        return null;
    }
}
