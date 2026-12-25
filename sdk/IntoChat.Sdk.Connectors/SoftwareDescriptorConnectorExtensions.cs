using System.Runtime.CompilerServices;
using IntoChat.Capabilities.Connections.Connectors;

namespace IntoChat.Software;

public static class SoftwareDescriptorConnectorExtensions
{
    private static readonly ConditionalWeakTable<SoftwareDescriptor, IReadOnlyList<ConnectorDefinition>> Attached = new();

    extension(SoftwareDescriptor descriptor)
    {
        public IReadOnlyList<ConnectorDefinition> Connectors
            => Attached.TryGetValue(descriptor, out var list) ? list : [];
    }

    public static SoftwareDescriptor WithConnectors(this SoftwareDescriptor descriptor, params ConnectorDefinition[] connectors)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(connectors);
        Attached.AddOrUpdate(descriptor, connectors);
        return descriptor;
    }
}
