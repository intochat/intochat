using DigitalBrain.Neurons;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;

namespace DigitalBrain.Capabilities.Connections;

public abstract class ConnectionNeuron<TState> : Neuron<TState>, IConnection, IConnectionInbound
    where TState : ConnectionState, new()
{
    private const string ValueSecret = ConnectionState.ValueSecret;
    private const string AccessSecret = ConnectionState.AccessSecret;
    private const string RefreshSecret = ConnectionState.RefreshSecret;
    private static readonly TimeSpan RefreshLead = TimeSpan.FromSeconds(30);

    private ConnectionAddress? _address;
    private bool _catalogued;

    protected static string AccessSecretName => AccessSecret;
    protected static string RefreshSecretName => RefreshSecret;
    private ConnectionAddress Address => _address ??= ResolveAddress();
    protected (string Brain, string Connector, string Connection) Key => Address.ToTuple();
    protected TState Snapshot => State;
    protected string FullKey => $"{Id.Brain.Value}/{Id.Key}";
    protected IServiceProvider ServiceProvider => Seat.Services;
    private ISecretSealer Sealer => GetRequiredService<ISecretSealer>();
    private IBrainSecretSealer? BrainSealer => GetService<IBrainSecretSealer>();
    private TimeProvider Clock => GetService<TimeProvider>() ?? Context.Time;
    private ConnectorDefinition Connector => GetRequiredService<IReadOnlyList<ConnectorDefinition>>()
        .FirstOrDefault(c => c.Id == Address.ConnectorId) ?? throw new InvalidOperationException($"No composed module declares connector '{Address.ConnectorId}'.");

    protected virtual async Task Record(TState next, Signal fact)
    {
        if (!_catalogued)
        {
            await Context.Get<IConnectionCatalog>(IConnectionCatalog.Id(Address.Brain.Value)).Subscribed().ConfigureAwait(true);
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
                (Signal)new ConnectionConnected(Address.ConnectorId, Address.ConnectionId, State.AuthMethodId, State.Account, probedAt)),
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
        if (State.IsConfigured) { return View(); }
        var (next, fact) = State.Adopt(Address.ConnectorId, Address.ConnectionId, authMethodId, account);
        await Record(next, fact);
        return View();
    }

    public async Task<Dictionary<string, SealedSecret>> ExportFor(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        RequireNotAppCaller();
        if (State.Secrets.Count == 0) { return new(StringComparer.Ordinal); }
        var part = BrainSealer;
        await Check("ExportFor", new BrainSealerIsAvailable(part is not null));
        var reSealed = new Dictionary<string, SealedSecret>(State.Secrets.Count, StringComparer.Ordinal);
        foreach (var (name, secret) in State.Secrets) { reSealed[name] = await part!.Seal(brainId, name, Sealer.Open(secret)); }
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

    public Task ShareInto(string brainId, string app) => Add(SharedRecipient.ForApp(brainId, app));
    public Task UnshareFrom(string brainId, string app) => Remove(SharedRecipient.ForApp(brainId, app));
    public Task<bool> IsSharedInto(string brainId, string app) => Task.FromResult(State.IsSharedWith(SharedRecipient.ForApp(brainId, app)));
    public Task ShareWith(string principalId) => Add(SharedRecipient.ForPrincipal(principalId));
    public Task UnshareWith(string principalId) => Remove(SharedRecipient.ForPrincipal(principalId));
    public Task<bool> IsSharedWith(string principalId) => Task.FromResult(State.IsSharedWith(SharedRecipient.ForPrincipal(principalId)));

    private async Task Add(SharedRecipient recipient) { var (next, fact) = State.Share(Address.ConnectorId, Address.ConnectionId, recipient.Value); if (!ReferenceEquals(next, State)) { await Record(next, fact); } }
    private async Task Remove(SharedRecipient recipient) { var (next, fact) = State.Unshare(Address.ConnectorId, Address.ConnectionId, recipient.Value); if (!ReferenceEquals(next, State)) { await Record(next, fact); } }
    internal static string SharingEntry(string principalId) => SharedRecipient.ForPrincipal(principalId).Value;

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

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000", Justification = "Preserved static helper surface.")]
    public static void AssertZeroTokenReturnType<T>() => ConnectionCredentialGuard.AssertZeroTokenReturnType<T>();

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000", Justification = "Preserved static helper surface.")]
    public static void AssertZeroTokenReturn<T>(T result, Credential credential) => ConnectionCredentialGuard.AssertZeroTokenReturn(result, credential);

    protected async Task MarkExpired(string detail) { var (next, fact) = State.Expire(Address.ConnectorId, Address.ConnectionId, detail); await Record(next, fact); }
    protected async Task MarkFailing(string detail) { var (next, fact) = State.Fail(Address.ConnectorId, Address.ConnectionId, detail); await Record(next, fact); }
    protected Task<SealedSecret> SealSecretAsync(string name, string plaintext) => SealAsync(name, plaintext);
    protected Task<string> OpenSecretAsync(SealedSecret secret) => OpenSecret(secret);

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

    private async Task<string> OpenSecret(SealedSecret secret) => BrainSeal.IsBrainSealed(secret) && BrainSealer is { } part ? await part.Open(Address.Brain.Value, secret) : Sealer.Open(secret);
    private bool BrainSealed => BrainSealer is not null && State.Secrets.Values.Any(BrainSeal.IsBrainSealed);
    private async Task<SealedSecret> SealAsync(string name, string plaintext) => BrainSealed && BrainSealer is { } part ? await part.Seal(Address.Brain.Value, name, plaintext) : Sealer.Seal(name, plaintext);
    private ConnectionAddress ResolveAddress() { var address = ConnectionAddress.Parse(FullKey); return address.ConnectorId == Id.Type ? address : throw new ArgumentException("A connection key must name the connector this neuron serves.", "key"); }
    private Task RequireAuthMethod(string operation, string authMethodId) => Check(operation, new AuthMethodIsOffered(Address.ConnectorId, authMethodId, Connector.AuthMethods.Contains(authMethodId, StringComparer.Ordinal)));
    private void RequireMember() => CallerAdmission.RequireBrainMember(Address.Brain.Value, $"Only a member of the owning brain can manage connection {Address.ConnectorId}/{Address.ConnectionId}.");
    private static void RequireNotAppCaller() => CallerAdmission.RequireNotAppCaller("Zero-token auth enforcement: sandbox and app callers cannot export or import raw connection secrets.");
    private ConnectionView View() => new(Address.ConnectorId, Address.ConnectionId, State.AuthMethodId, State.Status, State.Account, State.ExpiresAt, State.LastProbedAt, State.Detail);
    private T? GetService<T>() where T : class => ServiceProvider.GetService(typeof(T)) as T;
    private T GetRequiredService<T>() where T : class => ServiceProvider.GetService(typeof(T)) as T ?? throw new InvalidOperationException($"No service for type '{typeof(T)}' has been registered.");
}
