using IntoChat.Capabilities.Connections.Catalog;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Connections.Sealing;
using IntoChat.Capabilities.Secrets;
using IntoChat.Invocation;
using IntoChat.Neurons;
using IntoChat.Rules;
using Orleans.Runtime;

namespace IntoChat.Capabilities.Connections;

public abstract class ConnectionGrainBase<TState> : Neuron<TState>, IConnection, IConnectionInbound, IConnectionLifecycleHost<TState>
    where TState : ConnectionState, new()
{
    private readonly ConnectionLifecycle<TState> _lifecycle;
    private ConnectionAddress? _address;
    private bool _catalogued;

    protected ConnectionGrainBase(IPersistentState<TState> state)
        : base(state)
    {
        _lifecycle = new ConnectionLifecycle<TState>(this);
    }

    protected ConnectionGrainBase()
        : base()
    {
        _lifecycle = new ConnectionLifecycle<TState>(this);
    }

    protected static string AccessSecretName => "access_token";
    protected static string RefreshSecretName => "refresh_token";
    private ConnectionAddress Address => _address ??= ResolveAddress();
    protected (string Brain, string Connector, string Connection) Key => Address.ToTuple();
    protected TState Snapshot => State;
    protected string FullKey => $"{Id.Brain.Value}/{Id.Key}";

    ConnectionAddress IConnectionLifecycleHost<TState>.Address => Address;
    string IConnectionLifecycleHost<TState>.FullKey => FullKey;
    TState IConnectionLifecycleHost<TState>.State => State;
    TimeProvider IConnectionLifecycleHost<TState>.Clock => Clock;
    ISecretSealer IConnectionLifecycleHost<TState>.Sealer => GetRequiredService<ISecretSealer>();
    ConnectorDefinition IConnectionLifecycleHost<TState>.Connector => GetRequiredService<IReadOnlyList<ConnectorDefinition>>()
        .FirstOrDefault(c => c.Id == Address.ConnectorId)
        ?? throw new InvalidOperationException($"No composed module declares connector '{Address.ConnectorId}'.");
    IOAuthTokenExchange IConnectionLifecycleHost<TState>.OAuth => GetRequiredService<IOAuthTokenExchange>();

    Task IConnectionLifecycleHost<TState>.CheckRulesAsync(string operation, params Rule[] rules) => this.Check(operation, rules);
    Task IConnectionLifecycleHost<TState>.RecordAsync(TState next, Signal fact) => Record(next, fact);
    void IConnectionLifecycleHost<TState>.RequireMember() => IntoChat.Host.Runtime.OrleansCallerAmbient.RequireBrainMember(Address.Brain.Value, $"Only a member of the owning brain can manage connection {Address.ConnectorId}/{Address.ConnectionId}.");
    void IConnectionLifecycleHost<TState>.RequireNotAppCaller() => IntoChat.Host.Runtime.OrleansCallerAmbient.RequireNotAppCaller("Zero-token auth enforcement: sandbox and app callers cannot export or import raw connection secrets.");
    Task<ConnectionProbeResult> IConnectionLifecycleHost<TState>.ProbeCredentialAsync(Credential credential, CancellationToken ct) => ProbeAsync(credential, ct);
    Task<OAuthGrant> IConnectionLifecycleHost<TState>.AcceptOAuthGrantAsync(OAuthGrant grant) => AcceptGrantAsync(grant);
    Task<OAuthGrant> IConnectionLifecycleHost<TState>.RefreshOAuthGrantAsync(Credential credential, CancellationToken ct) => RefreshAsync(credential, ct);
    Task IConnectionLifecycleHost<TState>.OnConnectedAsync() => OnConnectedAsync();
    Task IConnectionLifecycleHost<TState>.OnDisconnectedAsync() => OnDisconnectedAsync();
    Task IConnectionLifecycleHost<TState>.OnCredentialRotatedAsync() => OnCredentialRotatedAsync();

    protected virtual async Task Record(TState next, Signal fact)
    {
        if (!_catalogued)
        {
            var catalogId = IConnectionCatalog.Id(Address.Brain.Value);
            var catalog = ContractGrainBridge.TryResolve(Services, typeof(IConnectionCatalog), catalogId, out var resolved) && resolved is IConnectionCatalog typed
                ? typed
                : GetRequiredService<INeuronProxies>().Get<IConnectionCatalog>(catalogId);
            await catalog.Subscribed();
            _catalogued = true;
        }

        await Save(next, fact);
    }

    protected Task PublishAsync(Signal signal) => Emit(signal);
    protected Task Commit(TState next, params Signal[] signals) => Save(next, signals);
    protected Task SaveQuietly(TState next) => Save(next, new ConnectionUpdated(Address.ConnectorId, Address.ConnectionId));
    public sealed override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await Activated(cancellationToken);
    }
    protected virtual Task Activated(CancellationToken cancellationToken) => Task.CompletedTask;
    protected abstract Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct);
    protected virtual Task<OAuthGrant> AcceptGrantAsync(OAuthGrant grant) => Task.FromResult(grant);

    protected virtual Task<OAuthGrant> RefreshAsync(Credential credential, CancellationToken ct)
        => credential.Refresh is null
            ? throw new InvalidOperationException("The connection has no refresh token.")
            : GetRequiredService<IOAuthTokenExchange>().RefreshAsync(FullKey, State.AuthMethodId, credential.Refresh, ct);

    protected virtual Task OnConnectedAsync() => Task.CompletedTask;
    protected virtual Task OnDisconnectedAsync() => Task.CompletedTask;
    protected virtual Task OnCredentialRotatedAsync() => Task.CompletedTask;

    public Task<ConnectionView> Read() => Task.FromResult(_lifecycle.View());
    public Task<ConnectionView> Connect(string authMethodId, string value) => _lifecycle.ConnectAsync(authMethodId, value);
    public virtual Task<ConnectionView> AcceptGrant(OAuthGrant grant) => _lifecycle.AcceptGrantAsync(grant);
    public Task<ConnectionView> Probe() => _lifecycle.ProbeAsync();
    public Task Disconnect() => _lifecycle.DisconnectAsync();
    public Task<ConnectionView> Adopt(string authMethodId, string? account) => _lifecycle.AdoptAsync(authMethodId, account);
    public Task<Dictionary<string, SealedSecret>> ExportFor(string brainId) => _lifecycle.ExportForAsync(brainId);
    public Task<ConnectionView> Import(string authMethodId, string? account, Dictionary<string, SealedSecret> secrets, ConnectionStatus status, string? detail)
        => _lifecycle.ImportAsync(authMethodId, account, secrets, status, detail);
    public Task ShareInto(string brainId, string app) => _lifecycle.ShareIntoAsync(brainId, app);
    public Task UnshareFrom(string brainId, string app) => _lifecycle.UnshareFromAsync(brainId, app);
    public Task<bool> IsSharedInto(string brainId, string app) => Task.FromResult(_lifecycle.IsSharedInto(brainId, app));
    public Task ShareWith(string principalId) => _lifecycle.ShareWithAsync(principalId);
    public Task UnshareWith(string principalId) => _lifecycle.UnshareWithAsync(principalId);
    public Task<bool> IsSharedWith(string principalId) => Task.FromResult(_lifecycle.IsSharedWith(principalId));

    protected Task<T> UseCredentialAsync<T>(Func<Credential, CancellationToken, Task<T>> call, CancellationToken ct) => _lifecycle.UseCredentialAsync(call, ct);
    protected Task MarkExpired(string detail) => _lifecycle.MarkExpiredAsync(detail);
    protected Task MarkFailing(string detail) => _lifecycle.MarkFailingAsync(detail);

    private ConnectionAddress ResolveAddress()
    {
        var address = ConnectionAddress.Parse(FullKey);
        return address.ConnectorId == Id.Type
            ? address
            : throw new ArgumentException("A connection key must name the connector this neuron serves.", "key");
    }

    private T GetRequiredService<T>() where T : class
        => Services.GetService(typeof(T)) as T ?? throw new InvalidOperationException($"No service for type '{typeof(T)}' has been registered.");
}
