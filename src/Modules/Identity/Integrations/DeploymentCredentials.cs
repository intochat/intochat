using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;

namespace IntoChat.OS.Modules.Identity.Integrations;

// The identity module's answer to "can this deployment use this sign-in method?".
// Reads the deployment registration as the module itself; never returns a secret value.
internal sealed class DeploymentCredentials(AuthorityNeurons neurons) : IDeploymentCredentials
{
    public async Task<IntegrationSnapshot> ReadAsync(string integrationId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(integrationId);
        using var own = neurons.Own();
        return await neurons.Integration(integrationId).Read().WaitAsync(ct).ConfigureAwait(false);
    }
}
