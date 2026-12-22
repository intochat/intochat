using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace DigitalBrain.Runtime.Http.Surface;

internal sealed class AssemblyContractIndex(
    Dictionary<string, Type>? plainAliases,
    Dictionary<string, Type>? plainFormer,
    Dictionary<string, Type>? allInterfaceAliases,
    (Type Class, string NeuronType)[] neuronImplementations)
{
    private static readonly string DigitalBrainAssemblyName = typeof(NeuronAliasAttribute).Assembly.GetName().Name!;
    private static readonly AssemblyContractIndex Empty = new(null, null, null, []);

    public (Type Class, string NeuronType)[] NeuronImplementations => neuronImplementations;

    public bool TryGetPlainByAlias(string name, out Type type)
        => TryLookup(plainAliases, name, out type);

    public bool TryGetPlainByFormer(string name, out Type type)
        => TryLookup(plainFormer, name, out type);

    public bool TryGetInterface(string name, out Type type)
        => TryLookup(allInterfaceAliases, name, out type);

    private static bool TryLookup(Dictionary<string, Type>? map, string name, out Type type)
    {
        if (map is not null && map.TryGetValue(name, out var found))
        {
            type = found;
            return true;
        }
        type = null!;
        return false;
    }

    public static AssemblyContractIndex Build(Assembly assembly)
    {
        if (!CanDeclareContracts(assembly)) { return Empty; }
        Dictionary<string, Type>? plainAliases = null;
        Dictionary<string, Type>? plainFormer = null;
        Dictionary<string, Type>? allInterfaceAliases = null;
        List<(Type Class, string NeuronType)>? implementations = null;

        foreach (var type in SafeTypes(assembly))
        {
            if (type.IsInterface)
            {
                IndexInterface(type, ref plainAliases, ref plainFormer, ref allInterfaceAliases);
                continue;
            }
            if (type.IsClass && !type.IsAbstract && type.GetCustomAttribute<NeuronAttribute>(inherit: false)?.Type is { Length: > 0 } neuronType)
            {
                implementations ??= [];
                implementations.Add((type, neuronType));
            }
        }

        return plainAliases is null && plainFormer is null && allInterfaceAliases is null && implementations is null
            ? Empty
            : new AssemblyContractIndex(plainAliases, plainFormer, allInterfaceAliases, implementations is null ? [] : [.. implementations]);
    }

    private static void IndexInterface(
        Type type,
        ref Dictionary<string, Type>? plainAliases,
        ref Dictionary<string, Type>? plainFormer,
        ref Dictionary<string, Type>? allInterfaceAliases)
    {
        var alias = type.GetCustomAttribute<NeuronAliasAttribute>(inherit: false);
        if (alias is null) { return; }
        var isPlain = PlainNeuronContracts.Is(type);
        if (!string.IsNullOrWhiteSpace(alias.Alias))
        {
            allInterfaceAliases ??= new Dictionary<string, Type>(StringComparer.Ordinal);
            allInterfaceAliases.TryAdd(alias.Alias, type);
            if (isPlain)
            {
                plainAliases ??= new Dictionary<string, Type>(StringComparer.Ordinal);
                plainAliases.TryAdd(alias.Alias, type);
            }
        }
        if (alias.Formerly is { Length: > 0 })
        {
            IndexFormerNames(type, alias.Formerly, isPlain, ref plainFormer, ref allInterfaceAliases);
        }
    }

    private static void IndexFormerNames(
        Type type,
        string[] formerly,
        bool isPlain,
        ref Dictionary<string, Type>? plainFormer,
        ref Dictionary<string, Type>? allInterfaceAliases)
    {
        foreach (var former in formerly)
        {
            if (string.IsNullOrWhiteSpace(former)) { continue; }
            allInterfaceAliases ??= new Dictionary<string, Type>(StringComparer.Ordinal);
            allInterfaceAliases.TryAdd(former, type);
            if (isPlain)
            {
                plainFormer ??= new Dictionary<string, Type>(StringComparer.Ordinal);
                plainFormer.TryAdd(former, type);
            }
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Contract interfaces and neuron types are preserved at compile time by AotPreservationGenerator.")]
    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error) { return error.Types.Where(static t => t is not null)!; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return []; }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Assembly references are inspected only as a fast filter; PlatformNotSupportedException falls back to true.")]
    private static bool CanDeclareContracts(Assembly assembly)
    {
        if (string.Equals(assembly.GetName().Name, DigitalBrainAssemblyName, StringComparison.Ordinal)) { return true; }
        try { return assembly.GetReferencedAssemblies().Any(r => string.Equals(r.Name, DigitalBrainAssemblyName, StringComparison.Ordinal)); }
        catch (PlatformNotSupportedException) { return true; }
    }
}
