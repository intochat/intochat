using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Host.Surface;

public static partial class NeuronContractDiscovery
{
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract interfaces are preserved by AotPreservationGenerator.")]
    public static DiscoveredNeuronContract Describe(Type contractType)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        var fullName = contractType.FullName ?? contractType.Name;
        var interfacePersonOnly = TryGetPersonOnlyReason(contractType, out var interfaceReason);
        var methods = contractType
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(static method => !method.IsSpecialName && !IsRestrictedAccessMethod(method))
            .OrderBy(static method => method.Name, StringComparer.Ordinal)
            .Select(method => DescribeMethod(contractType, method, interfacePersonOnly, interfaceReason))
            .ToArray();

        return new DiscoveredNeuronContract(
            Alias: CanonicalAliasOf(contractType),
            FullName: fullName,
            ShortName: contractType.Name,
            Namespace: contractType.Namespace,
            DefaultNeuronType: contractType.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type,
            AllAliases: AliasesOf(contractType),
            Methods: methods,
            IsSdkBuiltIn: false);
    }

    public static string CanonicalAliasOf(Type contractType)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        if (TryGetNeuronContractAlias(contractType) is { Length: > 0 } explicitAlias) { return explicitAlias.Trim().ToLowerInvariant(); }
        if (contractType.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias is { Length: > 0 } neuronAlias) { return neuronAlias.Trim().ToLowerInvariant(); }
        if (contractType.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type is { Length: > 0 } defaultType) { return defaultType.Trim().ToLowerInvariant(); }
        return DeriveAliasFromInterfaceName(contractType.Name);
    }

    public static string[] AliasesOf(Type contractType)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddIfPresent(set, CanonicalAliasOf(contractType));
        AddIfPresent(set, TryGetNeuronContractAlias(contractType));
        AddIfPresent(set, contractType.FullName);
        AddIfPresent(set, contractType.Name);
        AddIfPresent(set, DeriveAliasFromInterfaceName(contractType.Name));
        AddAttributeAliases(set, contractType);
        return [.. set.Order(StringComparer.OrdinalIgnoreCase)];
    }

    public static string FormatPromptCatalog(IReadOnlyList<DiscoveredNeuronContract> contracts)
    {
        ArgumentNullException.ThrowIfNull(contracts);
        if (contracts.Count == 0) { return "// No scoped Neuron contracts available."; }
        var sb = new StringBuilder();
        foreach (var contract in contracts) { AppendContractPrompt(sb, contract); }
        return sb.ToString();
    }

    private static DiscoveredContractMethod DescribeMethod(Type contractType, MethodInfo method, bool interfacePersonOnly, string? interfaceReason)
    {
        var methodPersonOnly = interfacePersonOnly || TryGetPersonOnlyReason(method, out _) || UsesConfirmationTypes(method);
        string? approvalReason = null;
        if (methodPersonOnly)
        {
            approvalReason = TryGetPersonOnlyReason(method, out var specific) && !string.IsNullOrWhiteSpace(specific)
                ? specific
                : !string.IsNullOrWhiteSpace(interfaceReason)
                    ? interfaceReason
                    : $"Calling {contractType.Name}.{method.Name} requires Person approval.";
        }
        return new DiscoveredContractMethod(method.Name, FormatMethodSignature(method), methodPersonOnly, approvalReason);
    }

    private static void AddAttributeAliases(HashSet<string> set, Type contractType)
    {
        if (contractType.GetCustomAttribute<NeuronAliasAttribute>(inherit: false) is { } aliasAttr)
        {
            AddIfPresent(set, aliasAttr.Alias);
            foreach (var former in aliasAttr.Formerly) { AddIfPresent(set, former); }
        }
        if (contractType.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false) is { } defaultTypeAttr)
        {
            AddIfPresent(set, defaultTypeAttr.Type);
        }
    }

    private static void AddIfPresent(HashSet<string> set, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) { set.Add(value.Trim()); }
    }

    private static void AppendContractPrompt(StringBuilder sb, DiscoveredNeuronContract contract)
    {
        sb.Append("// Contract alias: \"").Append(contract.Alias).Append('"');
        if (!string.IsNullOrWhiteSpace(contract.DefaultNeuronType)) { sb.Append(" | NeuronType: \"").Append(contract.DefaultNeuronType).Append('"'); }
        sb.AppendLine();
        sb.Append("// Acquire via: os.Get<").Append(contract.FullName).AppendLine(">(key)");
        sb.Append("interface ").Append(contract.FullName).AppendLine();
        sb.AppendLine("{");
        foreach (var method in contract.Methods)
        {
            if (method.RequiresPersonApproval) { sb.AppendLine("    [PersonOnly]"); }
            sb.Append("    ").Append(method.Signature).AppendLine(";");
        }
        sb.AppendLine("}");
        sb.AppendLine();
    }

    private static bool HasNeuronContractAttribute(Type type)
        => type.IsDefined(typeof(NeuronContractAttribute), inherit: false);

    private static string? TryGetNeuronContractAlias(Type type)
        => type.GetCustomAttribute<NeuronContractAttribute>(inherit: false)?.Alias;

    private static bool TryGetPersonOnlyReason(MemberInfo member, out string? reason)
    {
        if (member.GetCustomAttribute<PersonOnlyAttribute>(inherit: false) is { } direct)
        {
            reason = direct.Reason;
            return true;
        }
        reason = null;
        return false;
    }

    private static bool UsesConfirmationTypes(MethodInfo method)
        => IsConfirmationType(method.ReturnType) || method.GetParameters().Any(static p => IsConfirmationType(p.ParameterType));

    private static bool IsConfirmationType(Type type)
        => type == typeof(ConfirmationPlan)
            || type == typeof(ConfirmationResult)
            || (type.IsGenericType && type.GetGenericArguments().Any(IsConfirmationType));

    private static string DeriveAliasFromInterfaceName(string name)
        => (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) ? name[1..] : name).ToLowerInvariant();

    private static string FormatMethodSignature(MethodInfo method)
    {
        var returnType = FormatTypeName(method.ReturnType);
        var parameters = string.Join(", ", method.GetParameters().Select(static p => $"{FormatTypeName(p.ParameterType)} {p.Name}"));
        return $"{returnType} {method.Name}({parameters})";
    }

    private static string FormatTypeName(Type type)
    {
        if (type == typeof(void)) { return "void"; }
        if (type == typeof(string)) { return "string"; }
        if (type == typeof(int)) { return "int"; }
        if (type == typeof(long)) { return "long"; }
        if (type == typeof(bool)) { return "bool"; }
        if (type == typeof(double)) { return "double"; }
        if (type == typeof(object)) { return "object"; }
        if (type.IsArray) { return FormatTypeName(type.GetElementType()!) + "[]"; }
        if (type.IsGenericType)
        {
            var tick = type.Name.IndexOf('`', StringComparison.Ordinal);
            var baseName = tick > 0 ? type.Name[..tick] : type.Name;
            return $"{baseName}<{string.Join(", ", type.GetGenericArguments().Select(FormatTypeName))}>";
        }
        return type.Name;
    }
}
