using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;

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

/// <summary>Registry and <see cref="JsonSchemaExporter"/>-backed builder of <see cref="ToolSchema"/> entries for neuron contracts.</summary>
public static class ToolSchemas
{
    private const int MaxToolNameLength = 64;
    private static readonly char[] AliasSeparators = ['.', '-'];
    private static readonly ConcurrentDictionary<string, ToolSchema[]> ByContract = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<ToolSchema>> Cache = new();
    private static readonly JsonSchemaExporterOptions ExporterOptions = new()
    {
        TreatNullObliviousAsNonNullable = true,
        TransformSchemaNode = static (context, schema) =>
        {
            if (schema is JsonObject obj)
            {
                var description = context.PropertyInfo?.AttributeProvider?
                    .GetCustomAttributes(typeof(DescriptionAttribute), inherit: true)
                    .OfType<DescriptionAttribute>()
                    .FirstOrDefault()?.Description;
                if (!string.IsNullOrWhiteSpace(description))
                {
                    obj["description"] = description;
                }

                // Exclude private [JsonInclude] legacy shims (e.g. Command.Owner) from tool schemas.
                if (context.PropertyInfo is null
                    && obj["properties"] is JsonObject props)
                {
                    foreach (var jsonProp in context.TypeInfo.Properties)
                    {
                        if (jsonProp.AttributeProvider is PropertyInfo pi && pi.GetMethod?.IsPublic != true)
                        {
                            props.Remove(jsonProp.Name);
                        }
                    }
                }
            }

            return schema;
        },
    };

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

    /// <summary>Returns the tool schemas for <paramref name="contract"/>, building them via <see cref="JsonSchemaExporter"/> on first access.</summary>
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
            required.Add("key");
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
            required.Add(name);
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

        return root.ToJsonString(JsonSerializerOptions.Web);
    }

    private static JsonNode ExportParameterSchema(ParameterInfo param)
    {
        var underlying = Nullable.GetUnderlyingType(param.ParameterType) ?? param.ParameterType;
        var node = JsonSerializerOptions.Web.GetJsonSchemaAsNode(underlying, ExporterOptions);

        if (node is JsonObject obj)
        {
            var description = param.GetCustomAttribute<DescriptionAttribute>(inherit: false)?.Description;
            if (!string.IsNullOrWhiteSpace(description))
            {
                obj["description"] = description;
            }

            if (param.HasDefaultValue && param.DefaultValue is not null)
            {
                obj["default"] = JsonSerializer.SerializeToNode(param.DefaultValue, underlying, JsonSerializerOptions.Web);
            }
        }

        return node;
    }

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
