using IntoChat.OS.Capabilities.Connections.Integrations;

namespace IntoChat.OS.Host.Http.OAuth;

public interface IOAuthIntegrationResolver
{
    IIntegrationHandle Get(string integrationId);
}
