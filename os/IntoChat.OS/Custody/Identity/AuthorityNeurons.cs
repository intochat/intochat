using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Catalog;
using IntoChat.Capabilities.Connections.Requests;
using IntoChat.Host.Connections;
using IntoChat.Host.Orleans;
using IntoChat.Host.Vault;
using IntoChat.Modules.Identity.Accounts;

namespace IntoChat.Modules.Identity;

internal sealed class AuthorityNeurons(
    IServiceProvider services,
    StateStorePrincipalCredentialStore? credentials = null,
    Func<string, IConnection>? connectionOverride = null,
    Func<string, IConnectionInbound>? connectionInboundOverride = null)
{
    private readonly StateStorePrincipalCredentialStore _credentials = credentials ?? new StateStorePrincipalCredentialStore(services.GetService(typeof(IntoChat.State.IBrainStateStore)) as IntoChat.State.IBrainStateStore);

    public IBrainLifecycle Brain(string brainId) => SiloNeurons.Get<IBrainLifecycle>(services, IBrainLifecycle.Key(brainId));
    public IVault Vault(string owner) => SiloNeurons.Get<IVault>(services, IVault.Key(owner));
    public IVault BrainVault(string brainId) => SiloNeurons.Get<IVault>(services, IVault.ForBrain(brainId));
    public IPrincipalCredential Credential(string principalId) => _credentials.For(principalId);
    public IConnectionCatalog Connections(string brainId) => SiloNeurons.Get<IConnectionCatalog>(services, IConnectionCatalog.Key(brainId));
    public IConnectionRequests ConnectionRequests(string brainId) => SiloNeurons.Get<IConnectionRequests>(services, IConnectionRequests.Key(brainId));
    public IConnection Connection(string connectionKey) => connectionOverride is not null ? connectionOverride(connectionKey) : services.GetConnection(connectionKey);
    public IConnectionInbound ConnectionInbound(string connectionKey) => connectionInboundOverride is not null ? connectionInboundOverride(connectionKey) : services.GetConnectionInbound(connectionKey);

    public T CallerConnection<T>(IServiceProvider callerServices, string key) where T : class
        => typeof(T) == typeof(IConnection) && connectionOverride is not null
            ? (T)(object)connectionOverride(key)
            : callerServices.GetNeuron<T>(services, key);

    public IDisposable? Own()
        => services.GetService(typeof(CallerAuthority)) is CallerAuthority { Current: null } edge
            ? edge.Enter(edge.Module(IdentityModule.Id, BrainId.Kernel))
            : null;

    public IDisposable? AsIdentityModule()
        => services.GetService(typeof(CallerAuthority)) is CallerAuthority edge
            ? edge.Enter(edge.Module(IdentityModule.Id, BrainId.Kernel))
            : null;
}