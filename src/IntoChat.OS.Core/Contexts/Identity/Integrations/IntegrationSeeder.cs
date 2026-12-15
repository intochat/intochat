using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using Orleans.Runtime;

namespace IntoChat.OS.Modules.Identity.Integrations;

// Initializes integration consumers and warms the connector catalog on silo boot.
// Deployment defaults are resolved directly from IConfiguration on read by IntegrationNeuron — no boot-time grain seeding.
internal sealed class IntegrationSeeder(
    ConnectorCatalog? connectors = null,
    IEnumerable<IIntegrationStartup>? consumers = null) : IStartupTask
{
    public async Task Execute(CancellationToken cancellationToken)
    {
        foreach (var consumer in consumers ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            await consumer.InitializeAsync(cancellationToken);
        }

        if (connectors is not null)
        {
            await connectors.ListAsync(cancellationToken);
        }
    }
}
