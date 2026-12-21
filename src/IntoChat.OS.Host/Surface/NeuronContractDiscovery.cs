using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Access;
using DigitalBrain.Caching;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Host.Surface;

public static partial class NeuronContractDiscovery
{
    private static readonly BoundedCache<string, bool> AuthorityByName = new(4096, StringComparer.OrdinalIgnoreCase);

    public static bool IsAuthorityContract(string? contractName)
        => !string.IsNullOrWhiteSpace(contractName)
            && AuthorityByName.GetOrAdd(contractName.Trim(), static name => IsAuthorityName(name));

    public static bool IsAuthorityOrInternal(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return string.Equals(type.Namespace, "DigitalBrain.Confirmation", StringComparison.Ordinal)
            || HasRestrictedAccess(type)
            || DeclaresExplicitNonPublicAccess(type);
    }

    public static bool IsDiscoverableContract(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.IsInterface || type.ContainsGenericParameters || !type.IsVisible || IsAuthorityOrInternal(type))
        {
            return false;
        }

        return HasNeuronContractAttribute(type)
            || PlainNeuronContracts.Is(type)
            || type.IsDefined(typeof(NeuronAliasAttribute), inherit: false);
    }

    public static DiscoveredNeuronContract[] Discover(
        IEnumerable<Assembly>? assemblies = null,
        IReadOnlyCollection<string>? filterAliases = null)
    {
        var discovered = CollectDiscoverableContracts(assemblies);
        if (filterAliases is { Count: > 0 })
        {
            var normalizedFilter = NormalizeScopes(filterAliases);
            discovered = [.. discovered.Where(contract => MatchesAnyScope(contract.AllAliases, normalizedFilter))];
        }

        return [.. discovered
            .OrderBy(static item => item.Alias, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static item => item.FullName, StringComparer.Ordinal)];
    }

    public static bool IsContractAllowed(
        string requestedContract,
        Type? resolvedContractType,
        IReadOnlyCollection<string> allowedScopes)
    {
        ArgumentNullException.ThrowIfNull(allowedScopes);
        if (string.IsNullOrWhiteSpace(requestedContract) || allowedScopes.Count == 0) { return false; }

        var trimmed = requestedContract.Trim();
        if (IsAuthorityContract(trimmed) || (resolvedContractType is not null && IsAuthorityOrInternal(resolvedContractType)))
        {
            return false;
        }

        var normalizedAllowed = NormalizeScopes(allowedScopes);
        return normalizedAllowed.Count > 0 && MatchesAnyScope(CollectScopeCandidates(trimmed, resolvedContractType), normalizedAllowed);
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

    private static List<DiscoveredNeuronContract> CollectDiscoverableContracts(IEnumerable<Assembly>? assemblies)
    {
        var sourceAssemblies = (assemblies ?? AppDomain.CurrentDomain.GetAssemblies())
            .Where(static assembly => !assembly.IsDynamic)
            .Distinct();
        var discovered = new List<DiscoveredNeuronContract>();
        var seenTypes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var type in sourceAssemblies.SelectMany(LoadableTypes))
        {
            if (!IsDiscoverableContract(type)) { continue; }
            var fullName = type.FullName ?? type.Name;
            if (seenTypes.Add(fullName)) { discovered.Add(Describe(type)); }
        }

        return discovered;
    }

    private static HashSet<string> CollectScopeCandidates(string trimmed, Type? resolvedContractType)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { trimmed };
        var lastDot = trimmed.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < trimmed.Length - 1)
        {
            var shortName = trimmed[(lastDot + 1)..];
            candidates.Add(shortName);
            candidates.Add(DeriveAliasFromInterfaceName(shortName));
        }

        if (resolvedContractType is not null)
        {
            foreach (var alias in AliasesOf(resolvedContractType)) { candidates.Add(alias); }
        }

        return candidates;
    }

    private static bool IsAuthorityName(string name)
    {
        if (ResolveLoadedType(name) is { } resolved) { return IsAuthorityOrInternal(resolved); }
        var frameworkRoot = string.Equals(name, "DigitalBrain", StringComparison.OrdinalIgnoreCase);
        foreach (var type in LoadedTypes())
        {
            if (type.Namespace is not { Length: > 0 } ns || !IsAuthorityOrInternal(type)) { continue; }
            if (string.Equals(ns, name, StringComparison.OrdinalIgnoreCase)
                || (!frameworkRoot && ns.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase))
                || string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasRestrictedAccess(MemberInfo member)
    {
        foreach (var attribute in member.GetCustomAttributes(inherit: false))
        {
            if (attribute is PersonOnlyAttribute || (attribute is AccessAttribute access && access is not (PublicAttribute or SharedAttribute)))
            {
                return true;
            }
        }
        return false;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract interfaces and methods are preserved at compile time by AotPreservationGenerator.")]
    private static bool DeclaresExplicitNonPublicAccess(Type type)
    {
        if (!type.IsInterface) { return false; }
        var methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public).Where(static method => !method.IsSpecialName).ToArray();
        return methods.Length > 0 && methods.All(static method =>
            method.GetCustomAttribute<AccessAttribute>(inherit: false) is { } access && access is not PublicAttribute);
    }

    private static bool IsRestrictedAccessMethod(MethodInfo method)
        => method.GetCustomAttribute<AccessAttribute>(inherit: false) is { } access && access is not (PublicAttribute or SharedAttribute);

    private static IEnumerable<Type> LoadedTypes()
        => AppDomain.CurrentDomain.GetAssemblies().Where(static a => !a.IsDynamic).SelectMany(LoadableTypes);

    private static Type? ResolveLoadedType(string name)
        => LoadedTypes().FirstOrDefault(type =>
            (type.FullName is { } full && string.Equals(full, name, StringComparison.OrdinalIgnoreCase))
            || string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase));

    private static HashSet<string> NormalizeScopes(IEnumerable<string> scopes)
        => new(scopes.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()), StringComparer.OrdinalIgnoreCase);

    private static bool MatchesAnyScope(IEnumerable<string> candidates, HashSet<string> normalizedAllowed)
        => candidates.Any(normalizedAllowed.Contains);

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Neuron contract interfaces are preserved by AotPreservationGenerator.")]
    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error) { return error.Types.OfType<Type>(); }
    }
}
