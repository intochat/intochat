using IntoChat.Access;
using IntoChat.Capabilities.Connections.Integrations;
using Orleans.Concurrency;

namespace IntoChat.Modules.Identity.Integrations;

[Alias("integration.registration")]
[Orleans.Metadata.DefaultGrainType("integration.registration")]
[Internal, Secret]
internal interface IIntegration : IGrainWithStringKey
{
    [ReadOnly]
    Task<IntegrationSnapshot> Read();

    [PersonOnly("Installed apps cannot use provider registrations.")]
    Task<IntegrationSnapshot> Configure(ConfigureIntegration request);

    [PersonOnly("Installed apps cannot use provider registrations.")]
    Task<IntegrationSnapshot> Clear(string field);

    Task<ReleasedIntegration> Release();
}
