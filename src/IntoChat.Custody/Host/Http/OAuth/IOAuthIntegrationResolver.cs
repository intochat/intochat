using IntoChat.Capabilities.Connections.Integrations;

namespace IntoChat.Host.Http.OAuth;

public interface IOAuthIntegrationResolver
{
    IIntegrationHandle Get(string integrationId);
}
