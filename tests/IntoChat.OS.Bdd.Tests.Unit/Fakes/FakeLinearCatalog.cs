using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Linear;

namespace IntoChat.OS.Tests.Support.Fakes.Linear;

[Neuron(IConnectionCatalog.TypeName)]
public sealed class FakeLinearCatalog : Neuron, IConnectionCatalog
{
    public Task Subscribed() => Task.CompletedTask;

    public Task<ConnectionCatalog> Read() => Task.FromResult(new ConnectionCatalog
    {
        Revision = 1,
        Rows = [new CatalogRow("owner/connection/linear/main", LinearModule.ManifestName, "main", ConnectionStatus.Connected, "Acme", DateTimeOffset.UtcNow)],
    });

    public Task<ConnectionsView> Project()
        => Task.FromResult(new ConnectionsView(
            [new ConnectionRow("owner/connection/linear/main", LinearModule.ManifestName, "main", "Linear", "Acme", ConnectionStatus.Connected, null, 0, ConnectionKind.Account, [], DateTimeOffset.UtcNow)],
            []));
}
