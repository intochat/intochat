using IntoChat.Capabilities.Connections.Integrations;

namespace IntoChat.Capabilities.Connections.Connectors;

public interface IDeploymentCredentials
{
    Task<IntegrationSnapshot> ReadAsync(string integrationId, CancellationToken ct = default);
}
