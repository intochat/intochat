using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Host.Kernel;
using IntoChat.Modules;

namespace IntoChat.Kernel.Platform;

internal sealed class ConnectionTypeSource : IModuleTypeSource
{
    public IEnumerable<BrainType> TypesOf(ModuleDescriptor module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Connectors.Select(connector => Connector(connector, module.Id.ToString()));
    }

    private static BrainType Connector(ConnectorDefinition connector, string provider)
        => new(connector.Id, connector.Id, TypeKind.Connector, provider, connector.DisplayName,
            [.. connector.Neurons.Concat(connector.Signals).Select(type => type.FullName!)], []);
}
