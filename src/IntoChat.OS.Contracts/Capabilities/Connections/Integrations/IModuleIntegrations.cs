using System.Diagnostics.CodeAnalysis;

namespace IntoChat.OS.Capabilities.Connections.Integrations;

public interface IModuleIntegrations<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties)]
TModule> where TModule : class
{
    IIntegrationHandle Get(string integrationId);
}
