using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using System.Reflection;

namespace DigitalBrain.Capabilities.Connections;

public sealed class ConnectionNeuronTypes
{
    private readonly Dictionary<string, (Type Neuron, IReadOnlyList<CapabilityId> Provides)> _connectors = new(StringComparer.Ordinal);

    public ConnectionNeuronTypes(IEnumerable<Type> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        foreach (var group in modules.Distinct().GroupBy(static module => module.Assembly)) { ScanAssembly(group.Key, [.. group]); }
        Types = _connectors.Keys.ToHashSet(StringComparer.Ordinal);
    }

    private void ScanAssembly(Assembly assembly, Type[] selected)
    {
        var selectedSet = selected.ToHashSet();
        var allDeclaredModules = DeclaredModulesOf(assembly);
        foreach (var type in Loadable(assembly))
        {
            if (type is not { IsClass: true, IsAbstract: false } || !typeof(IConnection).IsAssignableFrom(type)) { continue; }
            if (type.GetCustomAttribute<NeuronAttribute>()?.Type is not { } connector) { continue; }
            var owners = OwningModules(type, allDeclaredModules);
            var effectiveOwners = owners.Count > 0 ? [.. owners.Where(selectedSet.Contains)] : selected;
            if (effectiveOwners.Length == 0) { continue; }
            var provides = effectiveOwners.SelectMany(static owner => ModuleManifest.Of(owner).Provides).Distinct().ToArray();
            if (!_connectors.TryGetValue(connector, out var known) || (known.Provides.Count == 0 && provides.Length > 0))
            {
                _connectors[connector] = (type, provides);
            }
        }
    }

    public IReadOnlySet<string> Types { get; }

    public Type? NeuronOf(string connector) => _connectors.TryGetValue(connector, out var entry) ? entry.Neuron : null;

    public IReadOnlyList<CapabilityId> ProvidesOf(string connector)
        => _connectors.TryGetValue(connector, out var entry) ? entry.Provides : [];

    private static Type[] DeclaredModulesOf(Assembly assembly)
        => [.. Loadable(assembly).Where(static t => t is { IsClass: true, IsAbstract: false }
            && typeof(DigitalBrain.Modules.Module).IsAssignableFrom(t)
            && t.IsDefined(typeof(ModuleAttribute), inherit: false))];

    private static List<Type> OwningModules(Type type, Type[] declaredModules)
    {
        if (declaredModules.Length <= 1 || string.IsNullOrEmpty(type.Namespace)) { return []; }
        var ns = type.Namespace;
        var bestLength = -1;
        var best = new List<Type>();
        foreach (var module in declaredModules)
        {
            var modNs = module.Namespace;
            if (string.IsNullOrEmpty(modNs)) { continue; }
            var matches = string.Equals(ns, modNs, StringComparison.Ordinal)
                || (ns.Length > modNs.Length && ns[modNs.Length] == '.' && ns.StartsWith(modNs, StringComparison.Ordinal));
            if (!matches) { continue; }
            if (modNs.Length > bestLength)
            {
                bestLength = modNs.Length;
                best.Clear();
                best.Add(module);
            }
            else if (modNs.Length == bestLength)
            {
                best.Add(module);
            }
        }
        return best;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Module neuron types are preserved at compile time by AotPreservationGenerator.")]
    private static IEnumerable<Type> Loadable(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error) { return error.Types.OfType<Type>(); }
    }
}
