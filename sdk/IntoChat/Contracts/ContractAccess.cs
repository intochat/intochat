using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using IntoChat.Access;
using IntoChat.Confirmation;

namespace IntoChat.Contracts;

public sealed record ContractMethod(
    string Name,
    string Signature,
    bool RequiresPersonApproval,
    string? ApprovalReason = null);

public sealed record ContractDescriptor(
    string Alias,
    string FullName,
    string ShortName,
    string? Namespace,
    string? DefaultNeuronType,
    bool IsAuthority,
    IReadOnlySet<string> AllAliases,
    IReadOnlyList<ContractMethod> Methods);

public static class ContractCatalog
{
    private static readonly ConcurrentDictionary<string, ContractDescriptor> ByFullName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, ContractDescriptor> ByAlias = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> AuthorityNamespaces = new(StringComparer.OrdinalIgnoreCase);

    public static void Register(params ContractDescriptor[] descriptors)
    {
        foreach (var descriptor in descriptors)
        {
            ByFullName[descriptor.FullName] = descriptor;
            if (descriptor.IsAuthority && !string.IsNullOrWhiteSpace(descriptor.Namespace))
            {
                AuthorityNamespaces[descriptor.Namespace] = 0;
            }

            foreach (var alias in descriptor.AllAliases)
            {
                ByAlias[alias] = descriptor;
            }
        }
    }

    public static bool IsAuthority(string? contractName)
    {
        if (string.IsNullOrWhiteSpace(contractName))
        {
            return false;
        }

        var trimmed = contractName.Trim();
        if (ByFullName.TryGetValue(trimmed, out var full))
        {
            return full.IsAuthority;
        }

        if (ByAlias.TryGetValue(trimmed, out var aliased))
        {
            return aliased.IsAuthority;
        }

        if (string.Equals(trimmed, "IntoChat.Confirmation", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var frameworkRoot = string.Equals(trimmed, "DigitalBrain", StringComparison.OrdinalIgnoreCase);
        foreach (var ns in AuthorityNamespaces.Keys)
        {
            if (string.Equals(ns, trimmed, StringComparison.OrdinalIgnoreCase)
                || (!frameworkRoot && ns.StartsWith(trimmed + ".", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsAuthorityOrInternal(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (ByFullName.TryGetValue(type.FullName ?? type.Name, out var registered))
        {
            return registered.IsAuthority;
        }

        return string.Equals(type.Namespace, "IntoChat.Confirmation", StringComparison.Ordinal)
            || HasRestrictedAccess(type)
            || DeclaresExplicitNonPublicAccess(type);
    }

    public static bool IsDiscoverable(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.IsInterface || type.ContainsGenericParameters || !type.IsVisible || IsAuthorityOrInternal(type))
        {
            return false;
        }

        return PlainNeuronContracts.Is(type) || type.IsDefined(typeof(NeuronAliasAttribute), inherit: false);
    }

    public static bool IsAllowed(string requestedContract, Type? resolvedType, IReadOnlyCollection<string> allowedScopes)
    {
        ArgumentNullException.ThrowIfNull(allowedScopes);
        if (string.IsNullOrWhiteSpace(requestedContract) || allowedScopes.Count == 0)
        {
            return false;
        }

        var trimmed = requestedContract.Trim();
        if (IsAuthority(trimmed) || (resolvedType is not null && IsAuthorityOrInternal(resolvedType)))
        {
            return false;
        }

        var allowed = new HashSet<string>(
            allowedScopes.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
        if (allowed.Count == 0)
        {
            return false;
        }

        if (allowed.Contains(trimmed))
        {
            return true;
        }

        if (ByFullName.TryGetValue(trimmed, out var d) || ByAlias.TryGetValue(trimmed, out d))
        {
            return d.AllAliases.Any(allowed.Contains);
        }

        return resolvedType is not null && AliasesOf(resolvedType).Any(allowed.Contains);
    }

    public static ContractDescriptor[] Discover(IReadOnlyCollection<string>? filterAliases = null)
    {
        var items = ByFullName.Values.Where(static d => !d.IsAuthority);
        if (filterAliases is { Count: > 0 })
        {
            var filter = new HashSet<string>(
                filterAliases.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()),
                StringComparer.OrdinalIgnoreCase);
            items = items.Where(d => d.AllAliases.Any(filter.Contains));
        }

        return [.. items
            .OrderBy(static d => d.Alias, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static d => d.FullName, StringComparer.Ordinal)];
    }

    public static ContractDescriptor Describe(Type contractType)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        var fullName = contractType.FullName ?? contractType.Name;
        if (ByFullName.TryGetValue(fullName, out var registered))
        {
            return registered;
        }

        return DescribeUnregistered(contractType, fullName);
    }

    public static string CanonicalAliasOf(Type contractType)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        if (ByFullName.TryGetValue(contractType.FullName ?? contractType.Name, out var registered))
        {
            return registered.Alias;
        }

        if (contractType.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias is { Length: > 0 } alias)
        {
            return alias.Trim().ToLowerInvariant();
        }

        if (contractType.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type is { Length: > 0 } defaultType)
        {
            return defaultType.Trim().ToLowerInvariant();
        }

        return DeriveAlias(contractType.Name);
    }

    public static string[] NormalizeScopeList(IEnumerable<string> scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        return [.. scopes
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => s.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    private static bool HasRestrictedAccess(MemberInfo member)
    {
        foreach (var attr in member.GetCustomAttributes(inherit: false))
        {
            if (attr is PersonOnlyAttribute || (attr is AccessAttribute access && access is not (PublicAttribute or SharedAttribute)))
            {
                return true;
            }
        }

        return false;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Fallback only for unregistered dynamic/test contract interfaces.")]
    private static bool DeclaresExplicitNonPublicAccess(Type type)
    {
        if (!type.IsInterface)
        {
            return false;
        }

        var methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public).Where(static m => !m.IsSpecialName).ToArray();
        return methods.Length > 0 && methods.All(static m =>
            m.GetCustomAttribute<AccessAttribute>(inherit: false) is { } access && access is not PublicAttribute);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Fallback only for unregistered dynamic/test contract interfaces.")]
    private static ContractDescriptor DescribeUnregistered(Type contractType, string fullName)
    {
        var interfacePersonOnly = contractType.GetCustomAttribute<PersonOnlyAttribute>(inherit: false);
        var methods = contractType
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(static m => !m.IsSpecialName && !(m.GetCustomAttribute<AccessAttribute>(inherit: false) is { } a && a is not (PublicAttribute or SharedAttribute)))
            .OrderBy(static m => m.Name, StringComparer.Ordinal)
            .Select(m =>
            {
                var methodPersonOnly = m.GetCustomAttribute<PersonOnlyAttribute>(inherit: false);
                var requiresApproval = interfacePersonOnly is not null || methodPersonOnly is not null || UsesConfirmationTypes(m);
                var reason = requiresApproval
                    ? (!string.IsNullOrWhiteSpace(methodPersonOnly?.Reason)
                        ? methodPersonOnly.Reason
                        : !string.IsNullOrWhiteSpace(interfacePersonOnly?.Reason)
                            ? interfacePersonOnly.Reason
                            : $"Calling {contractType.Name}.{m.Name} requires Person approval.")
                    : null;
                var parameters = string.Join(", ", m.GetParameters().Select(static p => $"{p.ParameterType.Name} {p.Name}"));
                return new ContractMethod(m.Name, $"{m.ReturnType.Name} {m.Name}({parameters})", requiresApproval, reason);
            })
            .ToArray();

        return new ContractDescriptor(
            Alias: CanonicalAliasOf(contractType),
            FullName: fullName,
            ShortName: contractType.Name,
            Namespace: contractType.Namespace,
            DefaultNeuronType: contractType.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type,
            IsAuthority: IsAuthorityOrInternal(contractType),
            AllAliases: AliasesOf(contractType),
            Methods: methods);
    }

    private static HashSet<string> AliasesOf(Type contractType)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            CanonicalAliasOf(contractType),
            contractType.FullName ?? contractType.Name,
            contractType.Name,
            DeriveAlias(contractType.Name),
        };

        if (contractType.GetCustomAttribute<NeuronAliasAttribute>(inherit: false) is { } aliasAttr)
        {
            if (!string.IsNullOrWhiteSpace(aliasAttr.Alias)) { set.Add(aliasAttr.Alias.Trim()); }
            foreach (var former in aliasAttr.Formerly)
            {
                if (!string.IsNullOrWhiteSpace(former)) { set.Add(former.Trim()); }
            }
        }

        if (contractType.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type is { Length: > 0 } defaultType)
        {
            set.Add(defaultType.Trim());
        }

        return set;
    }

    private static bool UsesConfirmationTypes(MethodInfo method)
        => IsConfirmationType(method.ReturnType) || method.GetParameters().Any(static p => IsConfirmationType(p.ParameterType));

    private static bool IsConfirmationType(Type type)
        => type == typeof(ConfirmationPlan)
            || type == typeof(ConfirmationResult)
            || (type.IsGenericType && type.GetGenericArguments().Any(IsConfirmationType));

    private static string DeriveAlias(string name)
        => (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) ? name[1..] : name).ToLowerInvariant();
}
