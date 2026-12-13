using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DigitalBrain.Invocation;

// A C# union is written as its case's object with a "$case" member naming the case type; plain System.Text.Json writes the
// case's members only, so the case is lost on the way back.
internal sealed class UnionJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeof(IUnion).IsAssignableFrom(typeToConvert) && typeToConvert.IsDefined(typeof(UnionAttribute), inherit: false);

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "JIT fallback only; under Native AOT RuntimeTypeInfoResolver handles IUnion types without MakeGenericType.")]
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(UnionJsonConverter<>).MakeGenericType(typeToConvert))!;
}

[UnconditionalSuppressMessage("Trimming", "IL2090", Justification = "Union case constructors are preserved at compile time by AotPreservationGenerator.")]
internal sealed class UnionJsonConverter<T> : JsonConverter<T> where T : IUnion
{
    internal const string Tag = "$case";

    private static readonly ConcurrentDictionary<string, ConstructorInfo> Cases = new(
        typeof(T).GetConstructors()
            .Where(static c => c.GetParameters().Length == 1)
            .ToDictionary(static c => c.GetParameters()[0].ParameterType.Name));

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "JIT fallback; Native AOT deserializes via RuntimeProtocol.Deserialize.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "JIT fallback; Native AOT deserializes via RuntimeProtocol.Deserialize.")]
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var node = JsonNode.Parse(ref reader)?.AsObject() ?? throw new JsonException($"{typeof(T).Name}: null is not a case.");
        var name = node[Tag]?.GetValue<string>() ?? throw new JsonException($"{typeof(T).Name}: missing {Tag}.");
        if (!Cases.TryGetValue(name, out var constructor)) { throw new JsonException($"{typeof(T).Name}: unknown case {name}."); }
        node.Remove(Tag);
        var caseType = constructor.GetParameters()[0].ParameterType;
        object? value;
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            var buf = new System.Buffers.ArrayBufferWriter<byte>(128);
            using (var w = new Utf8JsonWriter(buf)) { node.WriteTo(w); }
            value = RuntimeProtocol.Deserialize(buf.WrittenSpan, caseType);
        }
        else
        {
            value = node.Deserialize(caseType, options);
        }

        return (T)constructor.Invoke([value]);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "JIT fallback; Native AOT serializes via RuntimeProtocol.SerializeToElement.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "JIT fallback; Native AOT serializes via RuntimeProtocol.SerializeToElement.")]
    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        var inner = value.Value ?? throw new JsonException($"{typeof(T).Name}: a default union has no case.");
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            var elem = RuntimeProtocol.SerializeToElement(inner, inner.GetType());
            writer.WriteStartObject();
            writer.WriteString(Tag, CaseName(inner.GetType()));
            foreach (var prop in elem.EnumerateObject())
            {
                prop.WriteTo(writer);
            }

            writer.WriteEndObject();
            return;
        }

        var members = JsonSerializer.SerializeToNode(inner, inner.GetType(), options)!.AsObject();
        var tagged = new JsonObject { [Tag] = CaseName(inner.GetType()) };
        foreach (var (key, member) in members.ToList())
        {
            members.Remove(key);
            tagged[key] = member;
        }

        tagged.WriteTo(writer, options);
    }

    // Stored unions need concrete cases: a runtime subtype of a case parameter (an Outcome's Refusal) could not be read back.
    private static string CaseName(Type type) =>
        Cases.TryGetValue(type.Name, out var constructor) && constructor.GetParameters()[0].ParameterType == type
            ? type.Name
            : throw new JsonException($"{typeof(T).Name}: {type.Name} is not one of its cases; only exact case types can be stored.");
}
