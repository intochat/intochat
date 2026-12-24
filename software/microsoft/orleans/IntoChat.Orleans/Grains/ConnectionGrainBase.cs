using IntoChat.Capabilities.Connections.Catalog;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Connections.Sealing;
using IntoChat.Capabilities.Secrets;
using IntoChat.UI;
using Orleans.Runtime;

namespace IntoChat.Capabilities.Connections;

public abstract class ConnectionGrainBase<TState> : AggregateGrainBase<TState>, IConnection, IConnectionInbound
    where TState : ConnectionState, new()
{
    private const string ValueSecret = "value";
    private const string AccessSecret = "access";
    private const string RefreshSecret = "refresh";
    private static readonly TimeSpan RefreshLead = TimeSpan.FromSeconds(30);

    private (string Brain, string ConnectorId, string ConnectionId)? _address;
    private bool _catalogued;

    protected ConnectionGrainBase(IPersistentState<TState> state)
        : base(state)
    {
    }

    protected ConnectionGrainBase()
        : base()
    {
    }

    protected static string AccessSecretName => AccessSecret;
    protected static string RefreshSecretName => RefreshSecret;
    private (string Brain, string ConnectorId, string ConnectionId) Address => _address ??= ResolveAddress();
    protected (string Brain, string Connector, string Connection) Key => Address;
    protected TState Snapshot => State;
    protected string FullKey => $"{Id.Brain.Value}/{Id.Key}";
    private ISecretSealer Sealer => GetRequiredService<ISecretSealer>();
    private ConnectorDefinition Connector => GetRequiredService<IReadOnlyList<ConnectorDefinition>>()
        .FirstOrDefault(c => c.Id == Address.ConnectorId)
        ?? throw new InvalidOperationException($"No composed module declares connector '{Address.ConnectorId}'.");

    protected virtual async Task Record(TState next, Signal fact)
    {
        if (!_catalogued)
        {
            await Get<IConnectionCatalog>(IConnectionCatalog.Id(Address.Brain)).Subscribed().ConfigureAwait(true);
            _catalogued = true;
        }

        await Save(next, fact).ConfigureAwait(true);
    }

    protected Task PublishAsync(Signal signal) => Publish(signal);
    protected Task Commit(TState next, params Signal[] signals) => Save(next, signals);
    protected Task SaveQuietly(TState next) => Save(next, new ConnectionUpdated(Address.ConnectorId, Address.ConnectionId));
    protected sealed override Task OnActivate(CancellationToken cancellationToken) => Activated(cancellationToken);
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

    public Task<ConnectionView> Read() => Task.FromResult(View());

    public async Task<ConnectionView> Connect(string authMethodId, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        RequireMember();
        await RequireAuthMethod("Connect", authMethodId);
        var isBrowser = Connector.OAuthMethods.Any(m => m.Id == authMethodId) || Connector.DeviceMethods.Any(m => m.Id == authMethodId);
        await Check("Connect", new AuthMethodIsNotBrowserLogin(Address.ConnectorId, authMethodId, isBrowser));
        var sealedVal = await SealAsync(ValueSecret, value);
        var (next, fact) = State.Connect(Address.ConnectorId, Address.ConnectionId, authMethodId, sealedVal);
        await Record(next, fact);
        await OnConnectedAsync();
        return View();
    }

    public virtual async Task<ConnectionView> AcceptGrant(OAuthGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        RequireMember();
        await RequireAuthMethod("AcceptGrant", grant.AuthMethodId);
        var accepted = await AcceptGrantAsync(grant);
        var access = await SealAsync(AccessSecret, accepted.AccessToken);
        var refresh = accepted.RefreshToken is { } rotated ? await SealAsync(RefreshSecret, rotated) : null;
        var (next, fact) = State.ConnectOAuth(Address.ConnectorId, Address.ConnectionId, accepted, access, refresh);
        await Record(next, fact);
        await OnConnectedAsync();
        return View();
    }

    public async Task<ConnectionView> Probe()
    {
        RequireMember();
        await Check("Probe", new ConnectionIsConfigured(State.Status != ConnectionStatus.Disconnected));
        var result = await RunProbeAsync();
        var probedAt = Clock.GetUtcNow();
        var (next, fact) = result.Outcome switch
        {
            ConnectionProbeOutcome.Connected => (State with { Status = ConnectionStatus.Connected, LastProbedAt = probedAt, Detail = result.Detail },
                new ConnectionConnected(Address.ConnectorId, Address.ConnectionId, State.AuthMethodId, State.Account, probedAt)),
            ConnectionProbeOutcome.Expired => State.Expire(Address.ConnectorId, Address.ConnectionId, result.Detail, probedAt),
            _ => State.Fail(Address.ConnectorId, Address.ConnectionId, result.Detail ?? "The probe reported failing status.", probedAt),
        };
        await Record(next, fact);
        return View();
    }

    private async Task<ConnectionProbeResult> RunProbeAsync()
    {
        try { return await ProbeAsync(await OpenAsync(), CancellationToken.None); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return ConnectionProbeResult.Failing($"The connector probe failed ({error.GetType().Name}).");
        }
    }

    public async Task Disconnect()
    {
        RequireMember();
        await OnDisconnectedAsync();
        var (next, fact) = State.Disconnect(Address.ConnectorId, Address.ConnectionId);
        await Record(next, fact);
    }

    public async Task<ConnectionView> Adopt(string authMethodId, string? account)
    {
        RequireNotAppCaller();
        await RequireAuthMethod("Adopt", authMethodId);
        if (State.Status != ConnectionStatus.Disconnected || State.Secrets.Count > 0) { return View(); }
        var (next, fact) = State.Adopt(Address.ConnectorId, Address.ConnectionId, authMethodId, account);
        await Record(next, fact);
        return View();
    }

    public async Task<Dictionary<string, SealedSecret>> ExportFor(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        RequireNotAppCaller();
        if (State.Secrets.Count == 0) { return new(StringComparer.Ordinal); }
        var reSealed = new Dictionary<string, SealedSecret>(State.Secrets.Count, StringComparer.Ordinal);
        foreach (var (name, secret) in State.Secrets) { reSealed[name] = await Sealer.Seal(brainId, name, Sealer.Open(secret)); }
        return reSealed;
    }

    public async Task<ConnectionView> Import(
        string authMethodId, string? account, Dictionary<string, SealedSecret> secrets, ConnectionStatus status, string? detail)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        RequireNotAppCaller();
        await RequireAuthMethod("Import", authMethodId);
        var next = State with { AuthMethodId = authMethodId, Account = account, Secrets = new Dictionary<string, SealedSecret>(secrets, StringComparer.Ordinal), Status = status, Detail = detail };
        Signal fact = status switch
        {
            ConnectionStatus.Connected => new ConnectionConnected(Address.ConnectorId, Address.ConnectionId, authMethodId, account),
            ConnectionStatus.Expired => new ConnectionExpired(Address.ConnectorId, Address.ConnectionId),
            ConnectionStatus.Failing => new ConnectionFailing(Address.ConnectorId, Address.ConnectionId, detail ?? ""),
            _ => new ConnectionDisconnected(Address.ConnectorId, Address.ConnectionId),
        };
        await Record(next, fact);
        return View();
    }

    public Task ShareInto(string brainId, string app) => Add($"app:{brainId}:{app}");
    public Task UnshareFrom(string brainId, string app) => Remove($"app:{brainId}:{app}");
    public Task<bool> IsSharedInto(string brainId, string app) => Task.FromResult(State.SharedInto.Contains($"app:{brainId}:{app}", StringComparer.Ordinal));
    public Task ShareWith(string principalId) => Add($"principal:{principalId}");
    public Task UnshareWith(string principalId) => Remove($"principal:{principalId}");
    public Task<bool> IsSharedWith(string principalId) => Task.FromResult(State.SharedInto.Contains($"principal:{principalId}", StringComparer.Ordinal));

    private async Task Add(string recipient) { var (next, fact) = State.Share(Address.ConnectorId, Address.ConnectionId, recipient); if (!ReferenceEquals(next, State)) { await Record(next, fact); } }
    private async Task Remove(string recipient) { var (next, fact) = State.Unshare(Address.ConnectorId, Address.ConnectionId, recipient); if (!ReferenceEquals(next, State)) { await Record(next, fact); } }

    protected async Task<T> UseCredentialAsync<T>(Func<Credential, CancellationToken, Task<T>> call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        ConnectionCredentialGuard.AssertZeroTokenReturnType<T>();
        if (State.Status == ConnectionStatus.Disconnected || State.Secrets.Count == 0) { throw new InvalidOperationException($"{Key.Connector}/{Key.Connection} is not connected."); }
        var credential = await OpenAsync();
        if (State.ExpiresAt is { } expiry && expiry <= Clock.GetUtcNow() + RefreshLead && credential.Refresh is not null) { credential = await RefreshCredentialAsync(credential, ct); }
        var result = await call(credential, ct);
        ConnectionCredentialGuard.AssertZeroTokenReturn(result, credential);
        return result;
    }

    private async Task<Credential> RefreshCredentialAsync(Credential credential, CancellationToken ct)
    {
        OAuthGrant refreshed;
        try { refreshed = await RefreshAsync(credential, ct); }
        catch (OAuthTokenExchangeException error) when (error.Failure == OAuthTokenFailure.ReconsentRequired) { await MarkExpired(error.Message); throw; }
        var access = await SealAsync(AccessSecret, refreshed.AccessToken);
        var refresh = refreshed.RefreshToken is { } rotated ? await SealAsync(RefreshSecret, rotated) : State.Secrets.TryGetValue(RefreshSecret, out var existing) ? existing : null;
        var secrets = new Dictionary<string, SealedSecret>(State.Secrets, StringComparer.Ordinal) { [AccessSecret] = access };
        if (refresh is not null) { secrets[RefreshSecret] = refresh; }
        var (next, fact) = State.UpdateSecrets(Address.ConnectorId, Address.ConnectionId, secrets, refreshed.ExpiresAt);
        await Record(next, fact);
        await OnCredentialRotatedAsync();
        return await OpenAsync();
    }

    protected async Task MarkExpired(string detail) { var (next, fact) = State.Expire(Address.ConnectorId, Address.ConnectionId, detail); await Record(next, fact); }
    protected async Task MarkFailing(string detail) { var (next, fact) = State.Fail(Address.ConnectorId, Address.ConnectionId, detail); await Record(next, fact); }

    private async Task<Credential> OpenAsync()
    {
        string? value = null, refresh = null;
        foreach (var (name, secret) in State.Secrets)
        {
            var opened = await OpenSecret(secret);
            if (name is ValueSecret or AccessSecret) { value = opened; } else if (name == RefreshSecret) { refresh = opened; }
        }
        return new(value ?? throw new InvalidOperationException("The connection holds no credential."), refresh);
    }

    private async Task<string> OpenSecret(SealedSecret secret) => BrainSeal.IsBrainSealed(secret) ? await Sealer.Open(Address.Brain, secret) : Sealer.Open(secret);
    private bool BrainSealed => State.Secrets.Values.Any(BrainSeal.IsBrainSealed);
    private async Task<SealedSecret> SealAsync(string name, string plaintext) => BrainSealed ? await Sealer.Seal(Address.Brain, name, plaintext) : Sealer.Seal(name, plaintext);
    private (string Brain, string ConnectorId, string ConnectionId) ResolveAddress()
    {
        var (brain, connector, connection) = ConnectionKeys.Parse(FullKey);
        return connector == Id.Type ? (brain, connector, connection) : throw new ArgumentException("A connection key must name the connector this neuron serves.", "key");
    }
    private Task RequireAuthMethod(string operation, string authMethodId) => Check(operation, new AuthMethodIsOffered(Address.ConnectorId, authMethodId, Connector.AuthMethods.Contains(authMethodId, StringComparer.Ordinal)));
    private void RequireMember() => IntoChat.Host.Runtime.OrleansCallerAmbient.RequireBrainMember(Address.Brain, $"Only a member of the owning brain can manage connection {Address.ConnectorId}/{Address.ConnectionId}.");
    private static void RequireNotAppCaller() => IntoChat.Host.Runtime.OrleansCallerAmbient.RequireNotAppCaller("Zero-token auth enforcement: sandbox and app callers cannot export or import raw connection secrets.");
    private ConnectionView View() => new(Address.ConnectorId, Address.ConnectionId, State.AuthMethodId, State.Status, State.Account, State.ExpiresAt, State.LastProbedAt, State.Detail);
    private T GetRequiredService<T>() where T : class => Services.GetService(typeof(T)) as T ?? throw new InvalidOperationException($"No service for type '{typeof(T)}' has been registered.");
}
