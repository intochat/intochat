using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Identity.Local.Directory;
using DigitalBrain.Identity.Local.Vault;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Connections;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Identity.Contracts.Integrations;
using IntoChat.OS.Modules.Identity.External;
using IntoChat.OS.Modules.Identity.Integrations;

namespace IntoChat.OS.Modules.Identity;

internal sealed class AuthorityNeurons(
    IGrainFactory grains,
    IServiceProvider services,
    Func<string, IConnection>? connectionOverride = null,
    Func<string, IConnectionInbound>? connectionInboundOverride = null)
{
    public DigitalBrain.Brains.IBrain Brain(string brainId) => SiloNeurons.Get<DigitalBrain.Brains.IBrain>(services, DigitalBrain.Brains.IBrain.Key(brainId));
    public IDirectory Directory() => SiloNeurons.Get<IDirectory>(services, IDirectory.Key);
    public IVault Vault(string owner) => SiloNeurons.Get<IVault>(services, IVault.Key(owner));
    public IPrincipalCredential Credential(string principalId) => Resolve<IPrincipalCredential>(principalId);
    public IExternalTicketReplay ExternalTicketReplay(string issuer, string jti) => Resolve<IExternalTicketReplay>(IExternalTicketReplay.Key(issuer, jti));
    public IIntegration Integration(string integrationId) => Resolve<IIntegration>(IntegrationNeuron.KeyPrefix + integrationId);
    public IConnectionCatalog Connections(string brainId) => SiloNeurons.Get<IConnectionCatalog>(services, IConnectionCatalog.Key(brainId));
    public IBrainEntries Entries(string brainId) => Resolve<IBrainEntries>(brainId);
    public IConnectionRequests ConnectionRequests(string brainId) => SiloNeurons.Get<IConnectionRequests>(services, IConnectionRequests.Key(brainId));
    public IConnection Connection(string connectionKey) => connectionOverride is not null ? connectionOverride(connectionKey) : services.GetConnection(connectionKey);
    public IConnectionInbound ConnectionInbound(string connectionKey) => connectionInboundOverride is not null ? connectionInboundOverride(connectionKey) : services.GetConnectionInbound(connectionKey);

    public T CallerConnection<T>(IServiceProvider callerServices, string key) where T : class
        => typeof(T) == typeof(IConnection) && connectionOverride is not null
            ? (T)(object)connectionOverride(key)
            : callerServices.GetNeuron<T>(services, key);

    public IDisposable? Own()
        => services.GetService(typeof(EdgeAuthority)) is EdgeAuthority { Current: null } edge
            ? edge.Enter(edge.Module(IdentityModule.Id, BrainId.Kernel))
            : null;

    public IDisposable? AsIdentityModule()
        => services.GetService(typeof(EdgeAuthority)) is EdgeAuthority edge
            ? edge.Enter(edge.Module(IdentityModule.Id, BrainId.Kernel))
            : null;

    private T Resolve<T>(string key) where T : IGrainWithStringKey => grains.GetGrain<T>(key);
}
