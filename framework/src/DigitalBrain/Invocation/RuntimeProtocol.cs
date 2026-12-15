using System.Collections.Concurrent;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DigitalBrain.Invocation;

/// <summary>The wire options every invocation is encoded and decoded with.</summary>
public static class RuntimeProtocol
{
    private static readonly RuntimeTypeInfoResolver Resolver = new();

    /// <summary>
    /// Web defaults with a depth of 128: a bounded UI tree of 32 nodes, each with a children array, fits inside an invocation.
    /// Types resolve through registered contexts, then the runtime's source-generated context, then reflection.
    /// </summary>
    /// <remarks>Never serialize types from collectible load contexts (generated synapse sources) through these options: the System.Text.Json cache would pin the context and block unloading. Use <see cref="OptionsFor(Type)"/> and <see cref="Forget"/> instead.</remarks>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 128, TypeInfoResolver = Resolver, Converters = { new UnionJsonConverterFactory() } };

    /// <summary>
    /// Registers a contract's source-generated <c>JsonSerializerContext</c> (or any resolver) ahead of reflection. Register before the
    /// first call that uses its types: metadata already resolved for a type is cached by <see cref="Json"/>.
    /// </summary>
    public static void Register(IJsonTypeInfoResolver resolver) => Resolver.Register(resolver);

    /// <summary>Encodes <paramref name="value"/> to a self-owned <see cref="JsonElement"/> using AOT-safe reflection when dynamic code is unavailable.</summary>
    public static JsonElement SerializeToElement(object? value, Type type)
        => PooledJson.Encode(value, type);

    /// <summary>Wraps positional arguments into the JSON array shape the binders accept (an empty array stays empty).</summary>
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

    /// <summary>Encodes <paramref name="value"/> to UTF-8 JSON bytes using AOT-safe reflection when dynamic code is unavailable.</summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.SerializeAotBytes.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.SerializeAotBytes.")]
    public static byte[] SerializeToUtf8Bytes(object? value, Type type)
        => !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported
            ? RuntimeTypeInfoResolver.SerializeAotBytes(value, type)
            : JsonSerializer.SerializeToUtf8Bytes(value, type, OptionsFor(value?.GetType() ?? type));

    /// <summary>Decodes UTF-8 JSON bytes to <paramref name="type"/> using AOT-safe reflection when dynamic code is unavailable.</summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.DeserializeAotSpan.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.DeserializeAotSpan.")]
    public static object? Deserialize(ReadOnlySpan<byte> utf8Json, Type type)
        => !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported
            ? RuntimeTypeInfoResolver.DeserializeAotSpan(utf8Json, type)
            : JsonSerializer.Deserialize(utf8Json, type, OptionsFor(type));

    /// <summary>Decodes a <see cref="JsonElement"/> to <paramref name="type"/> using AOT-safe reflection when dynamic code is unavailable.</summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.DeserializeAotElement.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Guarded by RuntimeFeature.IsDynamicCodeSupported; AOT uses RuntimeTypeInfoResolver.DeserializeAotElement.")]
    public static object? Deserialize(JsonElement element, Type type)
        => !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported
            ? RuntimeTypeInfoResolver.DeserializeAotElement(element, type)
            : element.Deserialize(type, OptionsFor(type));

    private static readonly ConcurrentDictionary<AssemblyLoadContext, JsonSerializerOptions> PerContext = new();

    /// <summary>
    /// The options to (de)serialize <paramref name="type"/> with: <see cref="Json"/> for a type of non-collectible contexts; for a type
    /// that involves a collectible <see cref="AssemblyLoadContext"/> (a generated synapse source), options of that context cloned from
    /// <see cref="Json"/> whose metadata for the context's types uses reflection accessors only, so nothing they cache outlives
    /// <see cref="Forget"/> and keeps the context from unloading.
    /// </summary>
    /// <param name="type">The type being serialized; pass the runtime type when the declared one is not collectible.</param>
    /// <returns>The options.</returns>
    public static JsonSerializerOptions OptionsFor(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.IsCollectible || CollectibleContextOf(type) is not { } context) { return Json; }
        return PerContext.GetOrAdd(context, static _ => new JsonSerializerOptions(Json) { TypeInfoResolver = new CollectibleTypeInfoResolver(Resolver) });
    }

    /// <summary>Drops the options of <paramref name="context"/>; call before unloading it.</summary>
    /// <param name="context">The collectible context.</param>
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
