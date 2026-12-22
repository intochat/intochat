using System.Reflection;
using IntoChat.OS.Capabilities;
using IntoChat.OS.Modules;
using IntoChat.OS.Neurons;

namespace IntoChat.OS.Capabilities.Connections;

public sealed class ConnectionNeuronTypes
{
    private readonly Dictionary<string, (Type Neuron, IReadOnlyList<CapabilityId> Provides)> _connectors = new(StringComparer.Ordinal);

    public ConnectionNeuronTypes(IEnumerable<ModuleDescriptor> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        foreach (var descriptor in modules)
        {
            ScanModule(descriptor);
        }

        Types = _connectors.Keys.ToHashSet(StringComparer.Ordinal);
    }

    public ConnectionNeuronTypes(IEnumerable<Type> moduleTypes)
        : this(moduleTypes.Distinct().Select(ModuleCatalog.Resolve))
    {
    }

    private void ScanModule(ModuleDescriptor descriptor)
    {
        var candidateTypes = descriptor.NeuronTypes.Count > 0
            ? descriptor.NeuronTypes
            : Loadable(descriptor.ModuleType.Assembly);
        foreach (var type in candidateTypes)
        {
            if (type is not { IsClass: true, IsAbstract: false } || !typeof(IConnection).IsAssignableFrom(type)) { continue; }
            if (type.GetCustomAttribute<NeuronAttribute>()?.Type is not { } connector) { continue; }
            var provides = ResolveProvides(connector, descriptor);
            if (!_connectors.TryGetValue(connector, out var known) || (known.Provides.Count == 0 && provides.Count > 0))
            {
                _connectors[connector] = (type, provides);
            }
        }
    }

    private static IReadOnlyList<CapabilityId> ResolveProvides(string connector, ModuleDescriptor descriptor)
    {
        if (descriptor.Provides.Count == 0) { return []; }
        var matching = descriptor.Connectors.FirstOrDefault(c => string.Equals(c.Id, connector, StringComparison.Ordinal));
        if (matching is not null && matching.Neurons.Length > 0)
        {
            var contractCaps = matching.Neurons
                .Select(static n => n.GetCustomAttribute<CapabilityAttribute>(inherit: false)?.Id)
                .OfType<CapabilityId>()
                .Distinct()
                .ToArray();
            if (contractCaps.Length > 0) { return contractCaps; }
        }

        return descriptor.Provides;
    }

    public IReadOnlySet<string> Types { get; }

    public Type? NeuronOf(string connector) => _connectors.TryGetValue(connector, out var entry) ? entry.Neuron : null;

    public IReadOnlyList<CapabilityId> ProvidesOf(string connector)
        => _connectors.TryGetValue(connector, out var entry) ? entry.Provides : [];

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Module neuron types are preserved at compile time by AotPreservationGenerator.")]
    private static IEnumerable<Type> Loadable(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error) { return error.Types.OfType<Type>(); }
    }
}
