using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Capabilities.Connections.Catalog;
using IntoChat.Host.Connections;
using IntoChat.Host.Orleans;
using IntoChat.Host.Vault;
using IntoChat.Sdk.Secrets;
using IntoChat.Identity.Accounts;

namespace IntoChat.Identity;

internal interface IAuthorityConnectionOverrides
{
    IConnection? GetConnection(string connectionKey);
    IConnectionInbound? GetConnectionInbound(string connectionKey);
}

internal sealed class AuthorityNeurons(
    IServiceProvider services,
    StateStorePrincipalCredentialStore? credentials = null,
    IAuthorityConnectionOverrides? overrides = null)
{
    private readonly StateStorePrincipalCredentialStore _credentials = credentials ?? new StateStorePrincipalCredentialStore();

    public IBrainLifecycle Brain(string brainId) => SiloNeurons.Get<IBrainLifecycle>(services, IBrainLifecycle.Key(brainId));
    public IVault Vault(string owner) => SiloNeurons.Get<IVault>(services, IVault.Key(owner));
    public IVault BrainVault(string brainId) => SiloNeurons.Get<IVault>(services, IVault.ForBrain(brainId));
    public IPrincipalCredential Credential(string principalId) => _credentials.For(principalId);
    public IConnectionCatalog Connections(string brainId) => SiloNeurons.Get<IConnectionCatalog>(services, IConnectionCatalog.Key(brainId));
    public IConnectionRequests ConnectionRequests(string brainId) => SiloNeurons.Get<IConnectionRequests>(services, IConnectionRequests.Key(brainId));
    public IConnection Connection(string connectionKey) => overrides?.GetConnection(connectionKey) ?? services.GetConnection(connectionKey);
    public IConnectionInbound ConnectionInbound(string connectionKey) => overrides?.GetConnectionInbound(connectionKey) ?? services.GetConnectionInbound(connectionKey);

    public T CallerConnection<T>(IServiceProvider callerServices, string key) where T : class
        => typeof(T) == typeof(IConnection) && overrides?.GetConnection(key) is { } conn
            ? (T)(object)conn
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
