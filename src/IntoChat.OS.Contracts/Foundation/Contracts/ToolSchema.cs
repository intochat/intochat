using System.Buffers;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DigitalBrain.Contracts;

public sealed record ToolSchema(
    string Contract, string Name, string Method, string Description, string ParametersJson, string? DefaultKey, string? KeyPattern, bool ReadOnly);

public static class ToolSchemas
{
    private const int MaxToolNameLength = 64;
    private const int MaxSchemaDepth = 6;
    private static readonly ConcurrentDictionary<string, ToolSchema[]> ByContract = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<ToolSchema>> Cache = new();
    private static readonly JsonSerializerOptions SchemaSerializerOptions = CreateSerializerOptions();
    private static readonly JsonSchemaExporterOptions ExporterOptions = new() { TransformSchemaNode = TransformSchemaNode };

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Contract schema parameter types are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Contract schema parameter types are preserved by AotPreservationGenerator.")]
    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(static typeInfo =>
        {
            for (var i = typeInfo.Properties.Count - 1; i >= 0; i--)
            {
                if (typeInfo.Properties[i].AttributeProvider is PropertyInfo prop && prop.GetMethod?.IsPublic != true) { typeInfo.Properties.RemoveAt(i); }
            }
        });
        return new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = resolver, Converters = { new JsonStringEnumConverter() } };
    }

    public static void Register(ToolSchema[] schemas)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        foreach (var group in schemas.GroupBy(static schema => schema.Contract, StringComparer.Ordinal)) { ByContract[group.Key] = [.. group]; }
    }

    public static IReadOnlyList<ToolSchema> Of(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return contract.FullName is { } fullName && ByContract.TryGetValue(fullName, out var registered) ? registered : Cache.GetOrAdd(contract, BuildForContract);
    }

    public static string SchemaJsonOf(Type signalOrObjectType)
    {
        ArgumentNullException.ThrowIfNull(signalOrObjectType);
        return BuildTypeSchema(signalOrObjectType, 0, []).ToJsonString();
    }

    private static IReadOnlyList<ToolSchema> BuildForContract(Type contract)
    {
        if (!contract.IsInterface || contract.IsGenericType) { return []; }
        var alias = contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias;
        if (string.IsNullOrWhiteSpace(alias)) { return []; }
        var keyPattern = FindStringConstant(contract, "KeyPattern");
        var defaultKey = keyPattern is null ? DefaultNeuronKeyAttribute.Of(contract) : null;
        var methods = CollectEligibleMethods(contract);
        return methods.Count == 0 ? [] : [.. methods.GroupBy(static m => m.Name, StringComparer.Ordinal)
            .Select(g => BuildMethodSchema(contract.FullName ?? contract.Name, alias, g.Key, [.. g], defaultKey, keyPattern))];
    }

    private static ToolSchema BuildMethodSchema(
        string contractFullName, string alias, string methodName, List<MethodInfo> overloads, string? defaultKey, string? keyPattern)
    {
        var toolName = ToolSchemaNaming.BuildToolName(alias, methodName);
        if (toolName.Length > MaxToolNameLength) { toolName = toolName[..MaxToolNameLength].TrimEnd('_'); }
        var description = overloads.Select(static m => m.GetCustomAttribute<DescriptionAttribute>(inherit: false)?.Description)
            .FirstOrDefault(static d => !string.IsNullOrWhiteSpace(d)) ?? $"{alias}.{methodName}";
        var readOnly = overloads.All(static m => m.IsDefined(typeof(ReadOnlyCallAttribute), inherit: false));
        return new ToolSchema(contractFullName, toolName, methodName, description, BuildParametersJson(overloads, defaultKey, keyPattern), defaultKey, keyPattern, readOnly);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract interfaces and methods are preserved at compile time by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Contract interfaces and methods are preserved at compile time by AotPreservationGenerator.")]
    private static List<MethodInfo> CollectEligibleMethods(Type contract)
    {
        var result = new List<MethodInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var current in new[] { contract }.Concat(contract.GetInterfaces()))
        {
            if (current == typeof(IDisposable) || current == typeof(IAsyncDisposable)) { continue; }
            foreach (var method in current.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (method.IsSpecialName || method.IsGenericMethod || method.IsDefined(typeof(Access.PersonOnlyAttribute), inherit: false)) { continue; }
                var parameters = method.GetParameters();
                if (parameters.Any(static p => p.ParameterType.IsByRef)) { continue; }
                var sigKey = $"{method.Name}({string.Join(",", parameters.Select(static p => p.ParameterType.FullName ?? p.ParameterType.Name))})";
                if (seen.Add(sigKey)) { result.Add(method); }
            }
        }
        return result;
    }

    private static string BuildParametersJson(List<MethodInfo> overloads, string? defaultKey, string? keyPattern)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        if (defaultKey is null)
        {
            var keyDesc = string.IsNullOrWhiteSpace(keyPattern) ? "Target neuron key." : $"Target neuron key matching '{keyPattern}'.";
            properties["key"] = new JsonObject { ["type"] = "string", ["description"] = keyDesc };
            required.Add((JsonNode)JsonValue.Create("key")!);
        }
        foreach (var (name, info) in CollectParameters(overloads, properties))
        {
            if (info.Count == overloads.Count && !IsOptionalOrNullable(info.Param)) { required.Add((JsonNode)JsonValue.Create(name)!); }
        }
        var root = new JsonObject { ["type"] = "object", ["properties"] = properties };
        if (required.Count > 0) { root["required"] = required; }
        return SerializeNodeUtf8(root);
    }

    private static Dictionary<string, (ParameterInfo Param, int Count)> CollectParameters(List<MethodInfo> overloads, JsonObject properties)
    {
        var seenParams = new Dictionary<string, (ParameterInfo Param, int Count)>(StringComparer.Ordinal);
        foreach (var overload in overloads)
        {
            foreach (var param in overload.GetParameters())
            {
                if (param.ParameterType == typeof(CancellationToken) || string.IsNullOrWhiteSpace(param.Name)) { continue; }
                if (!properties.ContainsKey(param.Name)) { properties[param.Name] = ExportParameterSchema(param); }
                seenParams.TryGetValue(param.Name, out var existing);
                seenParams[param.Name] = (param, existing.Count + 1);
            }
        }
        return seenParams;
    }

    private static string SerializeNodeUtf8(JsonNode node)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer)) { node.WriteTo(writer); }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static JsonObject ExportParameterSchema(ParameterInfo param)
    {
        var underlying = Nullable.GetUnderlyingType(param.ParameterType) ?? param.ParameterType;
        var obj = BuildTypeSchema(underlying, 0, []);
        var description = param.GetCustomAttribute<DescriptionAttribute>(inherit: false)?.Description;
        if (!string.IsNullOrWhiteSpace(description)) { obj["description"] = description; }
        if (param.HasDefaultValue && param.DefaultValue is not null && TryCreateDefaultNode(param.DefaultValue, underlying) is { } defaultNode) { obj["default"] = defaultNode; }
        return obj;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Contract schema parameter types are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Contract schema parameter types are preserved by AotPreservationGenerator.")]
    private static JsonObject BuildTypeSchema(Type rawType, int depth, HashSet<Type> active)
    {
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
        {
            return ToolSchemaAotReflector.BuildTypeSchema(rawType, depth, active);
        }
        var type = Nullable.GetUnderlyingType(rawType) ?? rawType;
        if (depth > MaxSchemaDepth || ToolSchemaAotReflector.IsOpaqueJsonType(type) || !active.Add(type)) { return new JsonObject(); }
        try
        {
            var typeInfo = SchemaSerializerOptions.GetTypeInfo(type);
            return typeInfo.Kind switch
            {
                JsonTypeInfoKind.None => typeInfo.GetJsonSchemaAsNode(ExporterOptions) as JsonObject ?? new JsonObject(),
                JsonTypeInfoKind.Dictionary => new JsonObject { ["type"] = "object", ["additionalProperties"] = ChildSchema(typeInfo.ElementType, depth + 1, active) },
                JsonTypeInfoKind.Enumerable => new JsonObject { ["type"] = "array", ["items"] = ChildSchema(typeInfo.ElementType, depth + 1, active) },
                _ => BuildObjectSchema(type, typeInfo, depth, active),
            };
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
        {
            _ = active.Remove(type);
            return ToolSchemaAotReflector.BuildTypeSchema(type, depth, active);
        }
        finally { _ = active.Remove(type); }
    }

    private static JsonObject ChildSchema(Type? type, int depth, HashSet<Type> active)
        => type is null ? new JsonObject() : BuildTypeSchema(type, depth, active);

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract schema parameter types and properties are preserved by AotPreservationGenerator.")]
    private static JsonObject BuildObjectSchema(Type type, JsonTypeInfo typeInfo, int depth, HashSet<Type> active)
    {
        var props = new JsonObject();
        var req = new JsonArray();
        foreach (var prop in typeInfo.Properties)
        {
            var propSchema = BuildTypeSchema(prop.PropertyType, depth + 1, active);
            if (prop.AttributeProvider?.GetCustomAttributes(typeof(DescriptionAttribute), inherit: true).FirstOrDefault() is DescriptionAttribute desc
                && !string.IsNullOrWhiteSpace(desc.Description)) { propSchema["description"] = desc.Description; }
            props[prop.Name] = propSchema;
            if (!prop.IsGetNullable) { req.Add((JsonNode)JsonValue.Create(prop.Name)!); }
        }
        var result = new JsonObject { ["type"] = "object", ["properties"] = props };
        if (type.GetCustomAttribute<DescriptionAttribute>(inherit: true)?.Description is { Length: > 0 } typeDesc) { result["description"] = typeDesc; }
        if (req.Count > 0) { result["required"] = req; }
        return result;
    }

    private static JsonNode TransformSchemaNode(JsonSchemaExporterContext context, JsonNode schema)
    {
        var type = Nullable.GetUnderlyingType(context.TypeInfo.Type) ?? context.TypeInfo.Type;
        if (IsOpaqueJsonType(type)) { return new JsonObject(); }
        if (schema is not JsonObject obj) { return schema; }
        _ = obj.Remove("$schema");
        if (obj["type"] is JsonArray typeArr)
        {
            var nonNull = typeArr.OfType<JsonValue>().Select(static v => v.GetValue<string>()).Where(static s => s != "null").ToList();
            if (nonNull.Count == 1) { obj["type"] = nonNull[0]; }
        }
        return obj;
    }

    private static bool IsOpaqueJsonType(Type type)
        => type == typeof(JsonElement) || type == typeof(JsonDocument) || typeof(JsonNode).IsAssignableFrom(type) || type == typeof(object)
            || typeof(Type).IsAssignableFrom(type) || typeof(MemberInfo).IsAssignableFrom(type)
            || typeof(Assembly).IsAssignableFrom(type) || typeof(Exception).IsAssignableFrom(type);

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Enum fields are preserved at compile time by AotPreservationGenerator.")]
    private static JsonValue? TryCreateDefaultNode(object value, Type underlying)
    {
        if (underlying.IsEnum)
        {
            return value.ToString() is not { } name ? null : JsonValue.Create(
                underlying.GetField(name, BindingFlags.Public | BindingFlags.Static)?.GetCustomAttribute<JsonStringEnumMemberNameAttribute>(inherit: false)?.Name ?? name);
        }
        return value is string s ? JsonValue.Create(s) : value is bool b ? JsonValue.Create(b) : value is int i ? JsonValue.Create(i)
            : value is long l ? JsonValue.Create(l) : value is short sh ? JsonValue.Create(sh) : value is byte by ? JsonValue.Create(by)
            : value is uint ui ? JsonValue.Create(ui) : value is ulong ul ? JsonValue.Create(ul) : value is ushort us ? JsonValue.Create(us)
            : value is sbyte sb ? JsonValue.Create(sb) : value is double d ? JsonValue.Create(d) : value is float f ? JsonValue.Create(f)
            : value is decimal m ? JsonValue.Create(m) : JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture));
    }

    private static bool IsOptionalOrNullable(ParameterInfo param) => param.IsOptional || Nullable.GetUnderlyingType(param.ParameterType) is not null
        || (!param.ParameterType.IsValueType && new NullabilityInfoContext().Create(param).ReadState == NullabilityState.Nullable);

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract interfaces and constant fields are preserved at compile time by AotPreservationGenerator.")]
    private static string? FindStringConstant(Type contract, string name) => new[] { contract }.Concat(contract.GetInterfaces())
        .Select(t => t.GetField(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy))
        .Where(static f => f is { IsLiteral: true, IsInitOnly: false }).Select(static f => f!.GetRawConstantValue() as string).FirstOrDefault(static v => v is not null);
}
