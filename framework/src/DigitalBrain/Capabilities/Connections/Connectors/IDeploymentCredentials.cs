using DigitalBrain.Capabilities.Connections.Integrations;

namespace DigitalBrain.Capabilities.Connections.Connectors;

// Readiness of the deployment credential an auth method depends on (an OAuth client, an app key).
// Implemented by the identity module; the framework only asks.
public interface IDeploymentCredentials
{
    Task<IntegrationSnapshot> ReadAsync(string integrationId, CancellationToken ct = default);
}
