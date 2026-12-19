using DigitalBrain.Capabilities.Connections.Integrations;

namespace DigitalBrain.Runtime.Http.Connections.OAuth;

public interface IOAuthIntegrationResolver
{
    IIntegrationHandle Get(string integrationId);
}
