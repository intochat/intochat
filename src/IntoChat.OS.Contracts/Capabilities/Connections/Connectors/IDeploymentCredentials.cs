using IntoChat.OS.Capabilities.Connections.Integrations;

namespace IntoChat.OS.Capabilities.Connections.Connectors;

public interface IDeploymentCredentials
{
    Task<IntegrationSnapshot> ReadAsync(string integrationId, CancellationToken ct = default);
}
