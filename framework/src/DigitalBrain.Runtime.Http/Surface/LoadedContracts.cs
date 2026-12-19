using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Runtime.Http.Surface;

public static class LoadedContracts
{
    private static readonly ConditionalWeakTable<Assembly, AssemblyContractIndex> Indexes = [];
    private static readonly ConcurrentDictionary<Type, string> ResolvedNeuronTypes = new();

    public static Type Find(string name) => Find(name, assemblies: (IEnumerable<Assembly>?)null);
    public static Type Find(string name, IContractAssemblySource? source) => Find(name, source?.ContractAssemblies());

    public static Type Find(string name, IEnumerable<Assembly>? assemblies)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return TryFind(name, assemblies) ?? throw new TypeLoadException($"{name} is a neuron type of this brain, but this host does not carry its contract.");
    }

    public static Type Find(string name, IReadOnlyCollection<string>? allowedAssemblyNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return TryFind(name, allowedAssemblyNames) ?? throw new TypeLoadException($"{name} is a neuron type of this brain, but this host does not carry its contract.");
    }

    public static Type? TryFind(string name, IContractAssemblySource? source = null)
        => TryFind(name, source?.ContractAssemblies());

    public static Type? TryFind(string name, IEnumerable<Assembly>? assemblies)
    {
        if (string.IsNullOrWhiteSpace(name)) { return null; }
        var scope = assemblies is not null ? [.. assemblies.Where(static a => a is not null && !a.IsDynamic).Distinct()] : LoadedAssemblies();
        return SearchPlain(name, scope);
    }

    public static Type? TryFind(string name, IReadOnlyCollection<string>? allowedAssemblyNames)
    {
        if (string.IsNullOrWhiteSpace(name)) { return null; }
        if (allowedAssemblyNames is null) { return SearchPlain(name, LoadedAssemblies()); }
        var allowed = ExactNames(allowedAssemblyNames);
        return allowed.Count == 0 ? null : SearchPlain(name, ResolveExactNamedAssemblies(allowed));
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Contract interfaces and neuron types are preserved at compile time by AotPreservationGenerator.")]
    public static Type? TryFindInterface(string name, IContractAssemblySource? source = null)
    {
        if (string.IsNullOrWhiteSpace(name)) { return null; }
        var scope = source is not null
            ? [.. source.ContractAssemblies().Where(static a => a is not null && !a.IsDynamic).Distinct()]
            : LoadedAssemblies();
        foreach (var assembly in scope) { if (assembly.GetType(name, throwOnError: false) is { IsInterface: true } exact) { return exact; } }
        foreach (var assembly in scope) { if (IndexOf(assembly).TryGetInterface(name, out var aliased)) { return aliased; } }
        return null;
    }

    public static string CurrentName(string name) => CurrentName(name, assemblies: (IEnumerable<Assembly>?)null);
    public static string CurrentName(string name, IContractAssemblySource? source) => CurrentName(name, source?.ContractAssemblies());
    public static string CurrentName(string name, IEnumerable<Assembly>? assemblies) => string.IsNullOrWhiteSpace(name) ? name : TryFind(name, assemblies)?.FullName ?? name;
    public static string CurrentName(string name, IReadOnlyCollection<string>? allowedAssemblyNames) => string.IsNullOrWhiteSpace(name) ? name : TryFind(name, allowedAssemblyNames)?.FullName ?? name;

    public static string? ResolveNeuronType(Type contract, IEnumerable<Assembly>? implementationAssemblies = null)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (contract.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type is { Length: > 0 } defaultType) { return defaultType; }
        if (PlainNeuronContracts.TypeOf(contract) is { Length: > 0 } plainType) { return plainType; }
        if (implementationAssemblies is null && ResolvedNeuronTypes.TryGetValue(contract, out var cached)) { return cached; }

        var scope = implementationAssemblies is not null
            ? [.. implementationAssemblies.Where(static a => a is not null && !a.IsDynamic).Distinct()]
            : LoadedAssemblies();
        foreach (var assembly in scope)
        {
            foreach (var candidate in IndexOf(assembly).NeuronImplementations)
            {
                if (!contract.IsAssignableFrom(candidate.Class)) { continue; }
                if (implementationAssemblies is null) { ResolvedNeuronTypes.TryAdd(contract, candidate.NeuronType); }
                return candidate.NeuronType;
            }
        }

        var alias = contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias;
        if (!string.IsNullOrWhiteSpace(alias) && implementationAssemblies is null) { ResolvedNeuronTypes.TryAdd(contract, alias); }
        return alias;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Contract interfaces and neuron types are preserved at compile time by AotPreservationGenerator.")]
    private static Type? SearchPlain(string name, Assembly[] assemblies)
    {
        foreach (var assembly in assemblies) { if (assembly.GetType(name, throwOnError: false) is { } exact && PlainNeuronContracts.Is(exact)) { return exact; } }
        foreach (var assembly in assemblies) { if (IndexOf(assembly).TryGetPlainByAlias(name, out var aliased)) { return aliased; } }
        foreach (var assembly in assemblies) { if (IndexOf(assembly).TryGetPlainByFormer(name, out var former)) { return former; } }
        return null;
    }

    private static Assembly[] LoadedAssemblies() => [.. AppDomain.CurrentDomain.GetAssemblies().Where(static assembly => !assembly.IsDynamic)];

    private static HashSet<string> ExactNames(IReadOnlyCollection<string> allowedAssemblyNames)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in allowedAssemblyNames) { if (!string.IsNullOrWhiteSpace(raw)) { set.Add(raw.Trim()); } }
        return set;
    }

    private static Assembly[] ResolveExactNamedAssemblies(HashSet<string> allowed)
    {
        var loaded = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!assembly.IsDynamic && assembly.GetName().Name is { } simpleName && allowed.Contains(simpleName)) { loaded.TryAdd(simpleName, assembly); }
        }
        foreach (var missing in allowed)
        {
            if (!loaded.ContainsKey(missing) && TryLoadExact(missing) is { } assembly) { loaded.TryAdd(missing, assembly); }
        }
        return [.. loaded.Values];
    }

    private static Assembly? TryLoadExact(string simpleName)
    {
        try { return Assembly.Load(new AssemblyName(simpleName)); }
        catch (Exception error) when (error is FileNotFoundException or FileLoadException or BadImageFormatException or PlatformNotSupportedException)
        {
            return TryLoadFromBaseDirectory(simpleName);
        }
    }

    private static Assembly? TryLoadFromBaseDirectory(string simpleName)
    {
        if (!Directory.Exists(AppContext.BaseDirectory)) { return null; }
        var candidatePath = Path.Combine(AppContext.BaseDirectory, simpleName + ".dll");
        if (!File.Exists(candidatePath)) { return null; }
        try
        {
            var assemblyName = AssemblyName.GetAssemblyName(candidatePath);
            return string.Equals(assemblyName.Name, simpleName, StringComparison.Ordinal) ? Assembly.Load(assemblyName) : null;
        }
        catch (Exception error) when (error is FileNotFoundException or FileLoadException or BadImageFormatException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static AssemblyContractIndex IndexOf(Assembly assembly)
        => Indexes.GetValue(assembly, static asm => AssemblyContractIndex.Build(asm));
}
