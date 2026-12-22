namespace DigitalBrain.Capabilities.Connections.Integrations;

public interface IIntegrationStartup
{
    Task InitializeAsync(CancellationToken cancellationToken);
}
