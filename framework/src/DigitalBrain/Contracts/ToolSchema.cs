using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DigitalBrain.Contracts;

/// <summary>Compile-time or runtime JSON schema for one method of a neuron contract.</summary>
public sealed record ToolSchema(
    string Contract,
    string Name,
    string Method,
    string Description,
    string ParametersJson,
    string? DefaultKey,
    string? KeyPattern,
    bool ReadOnly);

/// <summary>Registry and AOT-safe builder of <see cref="ToolSchema"/> entries for neuron contracts.</summary>
public static class ToolSchemas
{
    private const int MaxToolNameLength = 64;
    private static readonly char[] AliasSeparators = ['.', '-'];
    private static readonly ConcurrentDictionary<string, ToolSchema[]> ByContract = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<ToolSchema>> Cache = new();

    /// <summary>Registers tool schemas for their contracts.</summary>
    public static void Register(ToolSchema[] schemas)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        if (schemas.Length == 0) { return; }

        foreach (var group in schemas.GroupBy(static schema => schema.Contract, StringComparer.Ordinal))
        {
            ByContract[group.Key] = [.. group];
        }
    }

    /// <summary>Returns the tool schemas for <paramref name="contract"/>, building them on first access.</summary>
    public static IReadOnlyList<ToolSchema> Of(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (contract.FullName is { } fullName && ByContract.TryGetValue(fullName, out var registered))
        {
            return registered;
        }

        return Cache.GetOrAdd(contract, BuildForContract);
    }

    private static IReadOnlyList<ToolSchema> BuildForContract(Type contract)
    {
        if (!contract.IsInterface || contract.IsGenericType)
        {
            return [];
        }

        var alias = contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias;
        if (string.IsNullOrWhiteSpace(alias))
        {
            return [];
        }

        var contractFullName = contract.FullName ?? contract.Name;
        var keyPattern = FindStringConstant(contract, "KeyPattern");
        var defaultKey = keyPattern is null ? DefaultNeuronKeyAttribute.Of(contract) : null;
        var methods = CollectEligibleMethods(contract);
        if (methods.Count == 0)
        {
            return [];
        }

        var schemas = new List<ToolSchema>();
        foreach (var group in methods.GroupBy(static m => m.Name, StringComparer.Ordinal))
        {
            var overloads = group.ToList();
            var toolName = BuildToolName(alias, group.Key);
            if (toolName.Length > MaxToolNameLength)
            {
                toolName = toolName[..MaxToolNameLength].TrimEnd('_');
            }

            var description = overloads
                .Select(static m => m.GetCustomAttribute<DescriptionAttribute>(inherit: false)?.Description)
                .FirstOrDefault(static d => !string.IsNullOrWhiteSpace(d))
                ?? $"{alias}.{group.Key}";

            var readOnly = overloads.All(static m => m.IsDefined(typeof(ReadOnlyCallAttribute), inherit: false));
            var parametersJson = BuildParametersJson(overloads, defaultKey, keyPattern);

            schemas.Add(new ToolSchema(
                Contract: contractFullName,
                Name: toolName,
                Method: group.Key,
                Description: description,
                ParametersJson: parametersJson,
                DefaultKey: defaultKey,
                KeyPattern: keyPattern,
                ReadOnly: readOnly));
        }

        return schemas;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract interfaces and methods are preserved at compile time by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Contract interfaces and methods are preserved at compile time by AotPreservationGenerator.")]
    private static List<MethodInfo> CollectEligibleMethods(Type contract)
    {
        var result = new List<MethodInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var hierarchy = new[] { contract }.Concat(contract.GetInterfaces());

        foreach (var current in hierarchy)
        {
            if (current == typeof(IDisposable) || current == typeof(IAsyncDisposable))
            {
                continue;
            }

            foreach (var method in current.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (method.IsSpecialName || method.IsGenericMethod || method.IsDefined(typeof(DigitalBrain.Access.PersonOnlyAttribute), inherit: false))
                {
                    continue;
                }

                var parameters = method.GetParameters();
                if (parameters.Any(static p => p.ParameterType.IsByRef))
                {
                    continue;
                }

                var sigKey = $"{method.Name}({string.Join(",", parameters.Select(static p => p.ParameterType.FullName ?? p.ParameterType.Name))})";
                if (seen.Add(sigKey))
                {
                    result.Add(method);
                }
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
            var keyDesc = string.IsNullOrWhiteSpace(keyPattern)
                ? "Target neuron key."
                : $"Target neuron key matching '{keyPattern}'.";
            properties["key"] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = keyDesc,
            };
            required.Add((JsonNode)JsonValue.Create("key")!);
        }

        var requiredNames = new HashSet<string>(StringComparer.Ordinal);
        var seenParams = new Dictionary<string, (ParameterInfo Param, int Count)>(StringComparer.Ordinal);

        foreach (var overload in overloads)
        {
            foreach (var param in overload.GetParameters())
            {
                if (param.ParameterType == typeof(CancellationToken) || string.IsNullOrWhiteSpace(param.Name))
                {
                    continue;
                }

                if (!properties.ContainsKey(param.Name))
                {
                    properties[param.Name] = ExportParameterSchema(param);
                }

                seenParams.TryGetValue(param.Name, out var existing);
                seenParams[param.Name] = (param, existing.Count + 1);
            }
        }

        foreach (var (name, info) in seenParams)
        {
            if (info.Count == overloads.Count && !IsOptionalOrNullable(info.Param))
            {
                requiredNames.Add(name);
            }
        }

        foreach (var name in requiredNames)
        {
            required.Add((JsonNode)JsonValue.Create(name)!);
        }

        var root = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
        };

        if (required.Count > 0)
        {
            root["required"] = required;
        }

        return SerializeNodeUtf8(root);
    }

    private static string SerializeNodeUtf8(JsonNode node)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            node.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static JsonObject ExportParameterSchema(ParameterInfo param)
    {
        var underlying = Nullable.GetUnderlyingType(param.ParameterType) ?? param.ParameterType;
        var obj = BuildTypeSchema(underlying, depth: 0);

        var description = param.GetCustomAttribute<DescriptionAttribute>(inherit: false)?.Description;
        if (!string.IsNullOrWhiteSpace(description))
        {
            obj["description"] = description;
        }

        if (param.HasDefaultValue && param.DefaultValue is not null && TryCreateDefaultNode(param.DefaultValue, underlying) is { } defaultNode)
        {
            obj["default"] = defaultNode;
        }

        return obj;
    }

    /// <summary>Builds a JSON Schema string for a record or signal parameter object type.</summary>
    public static string SchemaJsonOf(Type signalOrObjectType)
    {
        ArgumentNullException.ThrowIfNull(signalOrObjectType);
        return BuildTypeSchema(signalOrObjectType, depth: 0).ToJsonString();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract parameter types and public properties are preserved at compile time by AotPreservationGenerator.")]
    private static JsonObject BuildTypeSchema(Type rawType, int depth)
    {
        var type = Nullable.GetUnderlyingType(rawType) ?? rawType;
        if (depth > 6 || type == typeof(JsonElement) || type == typeof(JsonDocument) || typeof(JsonNode).IsAssignableFrom(type) || type == typeof(object))
        {
            return new JsonObject();
        }

        if (type == typeof(string) || type == typeof(char) || type == typeof(Guid) || type == typeof(Uri)
            || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly) || type == typeof(TimeOnly) || type == typeof(TimeSpan))
        {
            return new JsonObject { ["type"] = "string" };
        }

        if (type == typeof(bool))
        {
            return new JsonObject { ["type"] = "boolean" };
        }

        if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort)
            || type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong))
        {
            return new JsonObject { ["type"] = "integer" };
        }

        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
        {
            return new JsonObject { ["type"] = "number" };
        }

        if (type.IsEnum)
        {
            var values = new JsonArray();
            foreach (var name in Enum.GetNames(type))
            {
                values.Add((JsonNode)JsonValue.Create(EnumJsonName(type, name))!);
            }

            return new JsonObject
            {
                ["type"] = "string",
                ["enum"] = values,
            };
        }

        if (type == typeof(byte[]))
        {
            return new JsonObject { ["type"] = "string" };
        }

        if (TryGetDictionaryValueType(type, out var dictValType))
        {
            return new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = BuildTypeSchema(dictValType, depth + 1),
            };
        }

        if (TryGetEnumerableElementType(type, out var elemType))
        {
            return new JsonObject
            {
                ["type"] = "array",
                ["items"] = BuildTypeSchema(elemType, depth + 1),
            };
        }

        var props = new JsonObject();
        var req = new JsonArray();
        var typeDesc = type.GetCustomAttribute<DescriptionAttribute>(inherit: true)?.Description;
        var nullability = new NullabilityInfoContext();
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var jsonIgnore = prop.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>(inherit: true);
            if (prop.GetIndexParameters().Length > 0
                || prop.GetMethod?.IsPublic != true
                || (jsonIgnore is not null && jsonIgnore.Condition == System.Text.Json.Serialization.JsonIgnoreCondition.Always))
            {
                continue;
            }

            var jsonName = prop.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>(inherit: true)?.Name
                ?? JsonNamingPolicy.CamelCase.ConvertName(prop.Name);
            var propSchema = BuildTypeSchema(prop.PropertyType, depth + 1);
            var propDesc = prop.GetCustomAttribute<DescriptionAttribute>(inherit: true)?.Description;
            if (!string.IsNullOrWhiteSpace(propDesc))
            {
                propSchema["description"] = propDesc;
            }

            props[jsonName] = propSchema;

            var isNullable = Nullable.GetUnderlyingType(prop.PropertyType) is not null
                || (!prop.PropertyType.IsValueType && nullability.Create(prop).ReadState == NullabilityState.Nullable);
            if (!isNullable)
            {
                req.Add((JsonNode)JsonValue.Create(jsonName)!);
            }
        }

        var result = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
        };
        if (!string.IsNullOrWhiteSpace(typeDesc))
        {
            result["description"] = typeDesc;
        }

        if (req.Count > 0)
        {
            result["required"] = req;
        }

        return result;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Collection and dictionary interfaces on contract parameter types are preserved by AotPreservationGenerator.")]
    private static bool TryGetDictionaryValueType(Type type, [NotNullWhen(true)] out Type? valueType)
    {
        foreach (var face in new[] { type }.Concat(type.GetInterfaces()))
        {
            if (face.IsGenericType)
            {
                var def = face.GetGenericTypeDefinition();
                if ((def == typeof(IDictionary<,>) || def == typeof(IReadOnlyDictionary<,>))
                    && face.GetGenericArguments()[0] == typeof(string))
                {
                    valueType = face.GetGenericArguments()[1];
                    return true;
                }
            }
        }

        valueType = null;
        return false;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Collection interfaces on contract parameter types are preserved by AotPreservationGenerator.")]
    private static bool TryGetEnumerableElementType(Type type, [NotNullWhen(true)] out Type? elementType)
    {
        if (type.IsArray)
        {
            elementType = type.GetElementType()!;
            return true;
        }

        foreach (var face in new[] { type }.Concat(type.GetInterfaces()))
        {
            if (face.IsGenericType && face.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                elementType = face.GetGenericArguments()[0];
                return true;
            }
        }

        elementType = null;
        return false;
    }

    private static JsonValue? TryCreateDefaultNode(object value, Type underlying)
    {
        if (underlying.IsEnum)
        {
            var name = value.ToString();
            return name is null ? null : JsonValue.Create(EnumJsonName(underlying, name));
        }

        return value switch
        {
            string s => JsonValue.Create(s),
            bool b => JsonValue.Create(b),
            int i => JsonValue.Create(i),
            long l => JsonValue.Create(l),
            short sh => JsonValue.Create(sh),
            byte by => JsonValue.Create(by),
            uint ui => JsonValue.Create(ui),
            ulong ul => JsonValue.Create(ul),
            ushort us => JsonValue.Create(us),
            sbyte sb => JsonValue.Create(sb),
            double d => JsonValue.Create(d),
            float f => JsonValue.Create(f),
            decimal m => JsonValue.Create(m),
            _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture)),
        };
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Enum fields are preserved at compile time by AotPreservationGenerator.")]
    private static string EnumJsonName(Type enumType, string name)
        => enumType.GetField(name, BindingFlags.Public | BindingFlags.Static) is { } field
            ? field.GetCustomAttribute<System.Text.Json.Serialization.JsonStringEnumMemberNameAttribute>(inherit: false)?.Name ?? name
            : name;

    private static bool IsOptionalOrNullable(ParameterInfo param)
    {
        if (param.IsOptional || Nullable.GetUnderlyingType(param.ParameterType) is not null)
        {
            return true;
        }

        if (!param.ParameterType.IsValueType)
        {
            return new NullabilityInfoContext().Create(param).ReadState == NullabilityState.Nullable;
        }

        return false;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract interfaces and constant fields are preserved at compile time by AotPreservationGenerator.")]
    private static string? FindStringConstant(Type contract, string name)
        => new[] { contract }.Concat(contract.GetInterfaces())
            .Select(t => t.GetField(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy))
            .Where(static f => f is { IsLiteral: true, IsInitOnly: false })
            .Select(static f => f!.GetRawConstantValue() as string)
            .FirstOrDefault(static v => v is not null);

    private static string BuildToolName(string alias, string methodName)
    {
        var rawSegments = alias.Split(AliasSeparators, StringSplitOptions.RemoveEmptyEntries);
        var snakeSegments = rawSegments.Select(ToSnakeCase).Where(static s => s.Length > 0).ToList();
        var methodSnake = ToSnakeCase(methodName);
        if (methodSnake.Length > 0
            && (snakeSegments.Count == 0 || !string.Equals(snakeSegments[^1], methodSnake, StringComparison.Ordinal)))
        {
            snakeSegments.Add(methodSnake);
        }

        return string.Join("_", snakeSegments);
    }

    private static string ToSnakeCase(string input)
    {
        if (string.IsNullOrEmpty(input)) { return string.Empty; }

        var sb = new StringBuilder(input.Length + 4);
        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (char.IsUpper(ch))
            {
                if (i > 0 && (char.IsLower(input[i - 1]) || (i + 1 < input.Length && char.IsLower(input[i + 1]))))
                {
                    sb.Append('_');
                }
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '_')
            {
                sb.Append('_');
            }
        }

        return sb.ToString().Trim('_');
    }
}
