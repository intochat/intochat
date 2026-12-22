using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules;

namespace IntoChat.OS.Kernel.Platform;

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
