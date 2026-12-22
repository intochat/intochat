using System.Collections;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DigitalBrain.Contracts;

internal static class ToolSchemaAotReflector
{
    private const int MaxSchemaDepth = 6;

    internal static string SchemaJsonOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return BuildTypeSchema(type, 0, []).ToJsonString();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract schema parameter types are preserved by AotPreservationGenerator.")]
    internal static JsonObject BuildTypeSchema(Type rawType, int depth, HashSet<Type> active)
    {
        var type = Nullable.GetUnderlyingType(rawType) ?? rawType;
        if (depth > MaxSchemaDepth || IsOpaqueJsonType(type) || !active.Add(type)) { return new JsonObject(); }
        try
        {
            if (type.IsEnum) { return BuildEnumSchema(type); }
            if (TryBuildPrimitiveSchema(type) is { } primitive) { return primitive; }
            if (TryGetDictionaryValueType(type) is { } dictValueType)
            {
                return new JsonObject { ["type"] = "object", ["additionalProperties"] = BuildTypeSchema(dictValueType, depth + 1, active) };
            }
            if (TryGetEnumerableElementType(type) is { } elemType)
            {
                return new JsonObject { ["type"] = "array", ["items"] = BuildTypeSchema(elemType, depth + 1, active) };
            }
            return BuildObjectSchema(type, depth, active);
        }
        finally { _ = active.Remove(type); }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Enum fields are preserved by AotPreservationGenerator.")]
    private static JsonObject BuildEnumSchema(Type enumType)
    {
        var values = new JsonArray();
        foreach (var field in enumType.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var name = field.GetCustomAttribute<JsonStringEnumMemberNameAttribute>(inherit: false)?.Name ?? field.Name;
            values.Add((JsonNode)JsonValue.Create(name)!);
        }
        return new JsonObject { ["enum"] = values };
    }

    private static JsonObject? TryBuildPrimitiveSchema(Type type)
    {
        if (type == typeof(string) || type == typeof(char)) { return new JsonObject { ["type"] = "string" }; }
        if (type == typeof(bool)) { return new JsonObject { ["type"] = "boolean" }; }
        if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort)
            || type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong))
        {
            return new JsonObject { ["type"] = new JsonArray("string", "integer"), ["pattern"] = "^-?(?:0|[1-9]\\d*)$" };
        }
        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
        {
            return new JsonObject { ["type"] = new JsonArray("string", "number"), ["pattern"] = "^-?(?:0|[1-9]\\d*)(?:\\.\\d+)?(?:[eE][+-]?\\d+)?$" };
        }
        if (type == typeof(DateTime) || type == typeof(DateTimeOffset)) { return new JsonObject { ["type"] = "string", ["format"] = "date-time" }; }
        if (type == typeof(DateOnly)) { return new JsonObject { ["type"] = "string", ["format"] = "date" }; }
        if (type == typeof(TimeOnly) || type == typeof(TimeSpan)) { return new JsonObject { ["type"] = "string", ["format"] = "time" }; }
        if (type == typeof(Guid)) { return new JsonObject { ["type"] = "string", ["format"] = "uuid" }; }
        if (type == typeof(Uri)) { return new JsonObject { ["type"] = "string", ["format"] = "uri" }; }
        return null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Collection interfaces are preserved by AotPreservationGenerator.")]
    private static Type? TryGetDictionaryValueType(Type type)
    {
        foreach (var iface in new[] { type }.Concat(type.GetInterfaces()))
        {
            if (!iface.IsGenericType) { continue; }
            var def = iface.GetGenericTypeDefinition();
            if ((def == typeof(IDictionary<,>) || def == typeof(IReadOnlyDictionary<,>)) && iface.GetGenericArguments()[0] == typeof(string))
            {
                return iface.GetGenericArguments()[1];
            }
        }
        return null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Enumerable interfaces are preserved by AotPreservationGenerator.")]
    private static Type? TryGetEnumerableElementType(Type type)
    {
        if (type == typeof(string)) { return null; }
        if (type.IsArray) { return type.GetElementType(); }
        foreach (var iface in new[] { type }.Concat(type.GetInterfaces()))
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IEnumerable<>)) { return iface.GetGenericArguments()[0]; }
        }
        return typeof(IEnumerable).IsAssignableFrom(type) ? typeof(object) : null;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract schema properties are preserved by AotPreservationGenerator.")]
    private static JsonObject BuildObjectSchema(Type type, int depth, HashSet<Type> active)
    {
        var props = new JsonObject();
        var req = new JsonArray();
        var nullability = new NullabilityInfoContext();
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.GetMethod?.IsPublic != true || prop.GetIndexParameters().Length > 0) { continue; }
            if (prop.GetCustomAttribute<JsonIgnoreAttribute>(inherit: true)?.Condition == JsonIgnoreCondition.Always) { continue; }
            var jsonName = prop.GetCustomAttribute<JsonPropertyNameAttribute>(inherit: true)?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(prop.Name);
            var propSchema = BuildTypeSchema(prop.PropertyType, depth + 1, active);
            if (prop.GetCustomAttribute<DescriptionAttribute>(inherit: true)?.Description is { Length: > 0 } desc) { propSchema["description"] = desc; }
            props[jsonName] = propSchema;
            var isNullable = Nullable.GetUnderlyingType(prop.PropertyType) is not null
                || (!prop.PropertyType.IsValueType && nullability.Create(prop).ReadState == NullabilityState.Nullable);
            if (!isNullable) { req.Add((JsonNode)JsonValue.Create(jsonName)!); }
        }
        var result = new JsonObject { ["type"] = "object", ["properties"] = props };
        if (type.GetCustomAttribute<DescriptionAttribute>(inherit: true)?.Description is { Length: > 0 } typeDesc) { result["description"] = typeDesc; }
        if (req.Count > 0) { result["required"] = req; }
        return result;
    }

    internal static bool IsOpaqueJsonType(Type type)
        => type == typeof(JsonElement) || type == typeof(JsonDocument) || typeof(JsonNode).IsAssignableFrom(type) || type == typeof(object)
            || typeof(Type).IsAssignableFrom(type) || typeof(MemberInfo).IsAssignableFrom(type)
            || typeof(Assembly).IsAssignableFrom(type) || typeof(Exception).IsAssignableFrom(type);
}
