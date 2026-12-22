namespace IntoChat.OS.Capabilities.Connections.Integrations;

public interface IIntegrationStartup
{
    Task InitializeAsync(CancellationToken cancellationToken);
}
