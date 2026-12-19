using DigitalBrain.Capabilities.Connections.Integrations;

namespace DigitalBrain.Capabilities.Connections.Connectors;

public interface IDeploymentCredentials
{
    Task<IntegrationSnapshot> ReadAsync(string integrationId, CancellationToken ct = default);
}
