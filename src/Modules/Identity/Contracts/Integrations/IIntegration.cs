using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Integrations;
using Orleans.Concurrency;

namespace IntoChat.OS.Modules.Identity.Contracts.Integrations;

// Key: "integration/{id}". One deployment-level provider registration (a Google OAuth app, an AI key);
// every value lives in the vault and never appears in state, snapshots or signals.
[Alias("integration.registration")]
[Orleans.Metadata.DefaultGrainType("integration.registration")]
[Internal]
public interface IIntegration : IGrainWithStringKey
{
    [ReadOnly]
    Task<IntegrationSnapshot> Read();

    [PersonOnly("Installed apps cannot use provider registrations.")]
    Task<IntegrationSnapshot> Configure(ConfigureIntegration request);

    [PersonOnly("Installed apps cannot use provider registrations.")]
    Task<IntegrationSnapshot> Clear(string field);

    Task<ReleasedIntegration> Release();
}
