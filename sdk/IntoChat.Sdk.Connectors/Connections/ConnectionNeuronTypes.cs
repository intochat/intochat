using System.Reflection;
using IntoChat.Capabilities;
using IntoChat.Neurons;
using IntoChat.Sdk.Connectors;
using IntoChat.Software;

namespace IntoChat.Sdk.Connectors.Connections;

public sealed class ConnectionNeuronTypes
{
    private readonly Dictionary<string, (Type Neuron, IReadOnlyList<CapabilityId> Provides)> _connectors = new(StringComparer.Ordinal);

    public ConnectionNeuronTypes(IEnumerable<SoftwareDescriptor> packages)
    {
        ArgumentNullException.ThrowIfNull(packages);
        foreach (var descriptor in packages)
        {
            ScanPackage(descriptor);
        }

        Types = _connectors.Keys.ToHashSet(StringComparer.Ordinal);
    }

    private void ScanPackage(SoftwareDescriptor descriptor)
    {
        var assembly = descriptor.SoftwareType?.Assembly ?? descriptor.ContractsAssembly;
        if (assembly is null) { return; }

        foreach (var type in Loadable(assembly))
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

    private static IReadOnlyList<CapabilityId> ResolveProvides(string connector, SoftwareDescriptor descriptor)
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

    private static IEnumerable<Type> Loadable(Assembly assembly)
    {
        var registered = IntoChat.Contracts.AssemblyTypeRegistry.GetTypes(assembly);
        var result = new Type[registered.Length];
        for (var i = 0; i < registered.Length; i++)
        {
            result[i] = registered[i].Type;
        }
        return result;
    }
}
