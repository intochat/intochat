using System.Reflection;
using System.Text;
using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Architecture.Tests.Unit;

// D-014/A7A: the script-facing contract surface is a frozen public ABI. This module name-maps every contract
// project path, assembly name, namespace, type, method signature, attribute and signal alias a script can bind,
// so a refactor cannot silently rename, move or reshape one of them.
internal static class ContractSurface
{
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    // The contract projects a script pins with `#:project`, plus the shared OS contract facade.
    internal static readonly (string ProjectPath, string AssemblyName)[] Projects =
    [
        ("src/IntoChat.OS.Client/IntoChat.OS.Client.csproj", "IntoChat.OS.Client"),
        ("src/IntoChat.OS.Contracts/IntoChat.OS.Contracts.csproj", "IntoChat.OS.Contracts"),
        ("src/Modules/AI/Contracts/IntoChat.OS.Modules.AI.Contracts.csproj", "IntoChat.OS.Modules.AI.Contracts"),
        ("src/Modules/Identity/Contracts/IntoChat.OS.Modules.Identity.Contracts.csproj", "IntoChat.OS.Modules.Identity.Contracts"),
        ("src/Modules/Infrastructure/Contracts/IntoChat.OS.Modules.Infrastructure.Contracts.csproj", "IntoChat.OS.Modules.Infrastructure.Contracts"),
        ("src/Modules/Plugins/Contracts/IntoChat.OS.Modules.Plugins.Contracts.csproj", "IntoChat.OS.Modules.Plugins.Contracts"),
        ("src/Modules/Roslyn/Contracts/IntoChat.OS.Modules.Roslyn.Contracts.csproj", "IntoChat.OS.Modules.Roslyn.Contracts"),
        ("src/Modules/Workspace/Contracts/IntoChat.OS.Modules.Workspace.Contracts.csproj", "IntoChat.OS.Modules.Workspace.Contracts"),
    ];

    // The script-facing types the plan names explicitly; every other exported type in the same assemblies stays
    // pinned too, so the surface cannot shrink silently.
    internal static readonly Type[] Named =
    [
        typeof(IntoChat.OS.Modules.Microsoft.GitHub.IGitHubRepo),
        typeof(IntoChat.OS.Modules.Microsoft.GitHub.IGitHubPullRequest),
        typeof(IntoChat.OS.Modules.Microsoft.GitHub.IGitHubIssue),
        typeof(IntoChat.OS.Modules.Microsoft.GitHub.Signals.GitHubPrOpened),
        typeof(IntoChat.OS.Modules.Microsoft.GitHub.Signals.GitHubPrSynchronized),
        typeof(IntoChat.OS.Modules.Microsoft.GitHub.Signals.GitHubPrReadyForReview),
        typeof(IntoChat.OS.Modules.Apps.Tasks.ITasks),
        typeof(IntoChat.OS.Modules.Apps.Tasks.TasksChanged),
        typeof(IntoChat.OS.Modules.RelateDb.IRelateGraph),
        typeof(IntoChat.OS.Modules.Flutter.Conversations.IConversation),
        typeof(IntoChat.OS.Modules.AI.Agents.IAgentAsk),
    ];

    internal static readonly Assembly[] Assemblies = Projects
        .Select(project => Assembly.Load(project.AssemblyName))
        .ToArray();

    internal static string Capture() => Capture(Assemblies);

    internal static string Capture(IEnumerable<Assembly> assemblies)
    {
        var lines = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var assembly in assemblies.OrderBy(static assembly => assembly.GetName().Name, StringComparer.Ordinal))
        {
            var name = assembly.GetName().Name!;
            lines.Add($"assembly {name}");
            foreach (var type in assembly.GetExportedTypes()
                .Where(static type => type.Namespace?.StartsWith("OrleansCodeGen", StringComparison.Ordinal) != true)
                .OrderBy(static type => type.FullName, StringComparer.Ordinal))
            {
                lines.Add($"type {type.FullName}");
                lines.Add($"  attrs {Attributes(type.GetCustomAttributesData())}");
                lines.Add($"  bases {string.Join(", ", type.GetInterfaces().Select(Name).Order(StringComparer.Ordinal))}");
                lines.Add($"  kind {Kind(type)}");
                if (typeof(DigitalBrain.Signal).IsAssignableFrom(type))
                {
                    lines.Add($"  signal {SignalAlias(type)}");
                }
                if (type.IsEnum)
                {
                    lines.Add($"  enum {string.Join(", ", Enum.GetNames(type))}");
                }

                foreach (var (key, value) in SerializerIdentity(type))
                {
                    lines.Add($"  {key} {value}");
                }

                foreach (var constructor in type.GetConstructors(Members).OrderBy(static constructor => constructor.ToString(), StringComparer.Ordinal))
                {
                    lines.Add($"  ctor ({Parameters(constructor.GetParameters())})");
                }

                foreach (var method in type.GetMethods(Members).OrderBy(static method => method.ToString(), StringComparer.Ordinal))
                {
                    lines.Add($"  method {Method(method)}");
                }

                foreach (var property in type.GetProperties(Members).OrderBy(static property => property.Name, StringComparer.Ordinal))
                {
                    var id = property.GetCustomAttribute<IdAttribute>(inherit: false)?.Id;
                    lines.Add($"  property {TypeName(property.PropertyType)} {property.Name}{(id is null ? "" : $" [Id({id})]")}");
                }

                foreach (var field in type.GetFields(Members).Where(static field => field.IsLiteral || field.IsStatic).OrderBy(static field => field.Name, StringComparer.Ordinal))
                {
                    if (field.IsLiteral)
                    {
                        lines.Add($"  const {field.Name} = {Literal(field.GetRawConstantValue())}");
                    }
                }
            }
        }

        return string.Join("\n", lines) + "\n";
    }

    // The public markers that bind a type or method to the neuron/serializer/runtime: aliases, attributes and
    // serialized field ids. A refactor may not change any of these without an owner-approved ABI exception.
    internal static string Method(MethodInfo method)
        => $"{ReturnType(method.ReturnType)} {method.Name}({Parameters(method.GetParameters())}) {Attributes(method.GetCustomAttributesData())}".TrimEnd();

    internal static string Parameters(ParameterInfo[] parameters)
        => string.Join(", ", parameters.Select(static parameter =>
            $"{TypeName(parameter.ParameterType)} {parameter.Name}{(parameter.HasDefaultValue ? " = " + Literal(parameter.DefaultValue) : "")} {Attributes(parameter.GetCustomAttributesData())}".TrimEnd()));

    internal static string ReturnType(Type type) => TypeName(type);

    internal static string TypeName(Type type)
    {
        if (type.IsByRef)
        {
            return TypeName(type.GetElementType()!) + "&";
        }
        if (type.IsArray)
        {
            return TypeName(type.GetElementType()!) + "[]";
        }
        if (Nullable.GetUnderlyingType(type) is { } underlying)
        {
            return TypeName(underlying) + "?";
        }
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var name = definition.FullName ?? definition.Name;
            return $"{name}[{string.Join(", ", type.GetGenericArguments().Select(TypeName))}]";
        }
        return type.FullName ?? type.Name;
    }

    internal static string Name(Type type) => type.FullName ?? type.Name;

    internal static string SignalAlias(Type type)
        => type.GetCustomAttribute<DigitalBrain.SignalAttribute>(inherit: false)?.Alias ?? type.Name;

    internal static string Kind(Type type)
        => type.IsInterface ? "interface" : type.IsEnum ? "enum" : type.IsValueType ? "struct" : type.IsAbstract ? "abstract class" : "class";

    private static IEnumerable<(string Key, string Value)> SerializerIdentity(Type type)
    {
        if (type.GetCustomAttribute<AliasAttribute>(inherit: false)?.Alias is { } alias)
        {
            yield return ("alias", alias);
        }
        if (type.IsDefined(typeof(GenerateSerializerAttribute), inherit: false))
        {
            yield return ("serializer", "generated");
        }
        if (type.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias is { } neuronAlias)
        {
            yield return ("neuron-alias", neuronAlias);
        }
        if (type.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false) is { } defaultType)
        {
            yield return ("neuron-type", defaultType.Type);
        }
        if (type.GetCustomAttribute<DefaultNeuronKeyAttribute>(inherit: false) is { } defaultKey)
        {
            yield return ("neuron-key", defaultKey.Key);
        }
        if (type.GetCustomAttribute<DigitalBrain.SignalAttribute>(inherit: false) is { } signal)
        {
            yield return ("signal-alias", signal.Alias ?? type.Name);
        }
        foreach (var attribute in type.GetCustomAttributes<System.Text.Json.Serialization.JsonDerivedTypeAttribute>(inherit: false))
        {
            yield return ("json-derived", $"{TypeName(attribute.DerivedType)}:{attribute.TypeDiscriminator}");
        }
        foreach (var attribute in type.GetCustomAttributes<System.Text.Json.Serialization.JsonConverterAttribute>(inherit: false))
        {
            yield return ("json-converter", attribute.ConverterType is { } converter ? TypeName(converter) : "factory");
        }
    }

    internal static string Attributes(IEnumerable<CustomAttributeData> attributes)
    {
        var rendered = attributes
            .Select(static attribute => $"{attribute.AttributeType.FullName}({string.Join(", ", attribute.ConstructorArguments.Select(static argument => Literal(argument.Value)))}"
                + (attribute.NamedArguments.Count == 0 ? ")" : ", " + string.Join(", ", attribute.NamedArguments.Select(static named => $"{named.MemberName}={Literal(named.TypedValue.Value)}")) + ")"))
            .Order(StringComparer.Ordinal);
        return string.Join(" ", rendered);
    }

    private static string Literal(object? value) => value switch
    {
        null => "null",
        string text => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
        Type type => TypeName(type),
        char character => "'" + character + "'",
        _ => value.ToString() ?? "null",
    };

    internal static string WriteIfUpdated(string path, string content)
    {
        if (Environment.GetEnvironmentVariable("UPDATE_CONTRACT_SURFACE") == "1")
        {
            File.WriteAllText(path, content);
        }
        return content;
    }

    internal static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
