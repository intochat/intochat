using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Connections.Sealing;
using IntoChat.Capabilities.Secrets;
using IntoChat.Rules;

namespace IntoChat.Capabilities.Connections;

public interface IConnectionLifecycleHost<TState>
    where TState : ConnectionState, new()
{
    ConnectionAddress Address { get; }
    string FullKey { get; }
    TState State { get; }
    TimeProvider Clock { get; }
    ISecretSealer Sealer { get; }
    ConnectorDefinition Connector { get; }
    IOAuthTokenExchange OAuth { get; }
    Task CheckRulesAsync(string operation, params Rule[] rules);
    Task RecordAsync(TState next, Signal fact);
    void RequireMember();
    void RequireNotAppCaller();
    Task<ConnectionProbeResult> ProbeCredentialAsync(Credential credential, CancellationToken ct);
    Task<OAuthGrant> AcceptOAuthGrantAsync(OAuthGrant grant);
    Task<OAuthGrant> RefreshOAuthGrantAsync(Credential credential, CancellationToken ct);
    Task OnConnectedAsync();
    Task OnDisconnectedAsync();
    Task OnCredentialRotatedAsync();
}

public sealed class ConnectionLifecycle<TState>(IConnectionLifecycleHost<TState> host)
    where TState : ConnectionState, new()
{
    private const string ValueSecret = ConnectionState.ValueSecret;
    private const string AccessSecret = ConnectionState.AccessSecret;
    private const string RefreshSecret = ConnectionState.RefreshSecret;
    private static readonly TimeSpan RefreshLead = TimeSpan.FromSeconds(30);

    public ConnectionView View()
        => new(
            host.Address.ConnectorId,
            host.Address.ConnectionId,
            host.State.AuthMethodId,
            host.State.Status,
            host.State.Account,
            host.State.ExpiresAt,
            host.State.LastProbedAt,
            host.State.Detail);

    public async Task<ConnectionView> ConnectAsync(string authMethodId, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        host.RequireMember();
        await RequireAuthMethodAsync("Connect", authMethodId);
        var isBrowser = host.Connector.OAuthMethods.Any(m => m.Id == authMethodId)
            || host.Connector.DeviceMethods.Any(m => m.Id == authMethodId);
        await host.CheckRulesAsync("Connect", new AuthMethodIsNotBrowserLogin(host.Address.ConnectorId, authMethodId, isBrowser));
        var sealedVal = await SealSecretAsync(ValueSecret, value);
        var (next, fact) = host.State.Connect(host.Address.ConnectorId, host.Address.ConnectionId, authMethodId, sealedVal);
        await host.RecordAsync(next, fact);
        await host.OnConnectedAsync();
        return View();
    }

    public async Task<ConnectionView> AcceptGrantAsync(OAuthGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        host.RequireMember();
        await RequireAuthMethodAsync("AcceptGrant", grant.AuthMethodId);
        var accepted = await host.AcceptOAuthGrantAsync(grant);
        var access = await SealSecretAsync(AccessSecret, accepted.AccessToken);
        var refresh = accepted.RefreshToken is { } rotated ? await SealSecretAsync(RefreshSecret, rotated) : null;
        var (next, fact) = host.State.ConnectOAuth(host.Address.ConnectorId, host.Address.ConnectionId, accepted, access, refresh);
        await host.RecordAsync(next, fact);
        await host.OnConnectedAsync();
        return View();
    }

    public async Task<ConnectionView> ProbeAsync()
    {
        host.RequireMember();
        await host.CheckRulesAsync("Probe", new ConnectionIsConfigured(host.State.Status != ConnectionStatus.Disconnected));
        var result = await RunProbeAsync();
        var probedAt = host.Clock.GetUtcNow();
        var (next, fact) = result.Outcome switch
        {
            ConnectionProbeOutcome.Connected => (
                host.State with { Status = ConnectionStatus.Connected, LastProbedAt = probedAt, Detail = result.Detail },
                (Signal)new ConnectionConnected(host.Address.ConnectorId, host.Address.ConnectionId, host.State.AuthMethodId, host.State.Account, probedAt)),
            ConnectionProbeOutcome.Expired => host.State.Expire(host.Address.ConnectorId, host.Address.ConnectionId, result.Detail, probedAt),
            _ => host.State.Fail(host.Address.ConnectorId, host.Address.ConnectionId, result.Detail ?? "The probe reported failing status.", probedAt),
        };
        await host.RecordAsync(next, fact);
        return View();
    }

    public async Task DisconnectAsync()
    {
        host.RequireMember();
        await host.OnDisconnectedAsync();
        var (next, fact) = host.State.Disconnect(host.Address.ConnectorId, host.Address.ConnectionId);
        await host.RecordAsync(next, fact);
    }

    public async Task<ConnectionView> AdoptAsync(string authMethodId, string? account)
    {
        host.RequireNotAppCaller();
        await RequireAuthMethodAsync("Adopt", authMethodId);
        if (host.State.IsConfigured) { return View(); }
        var (next, fact) = host.State.Adopt(host.Address.ConnectorId, host.Address.ConnectionId, authMethodId, account);
        await host.RecordAsync(next, fact);
        return View();
    }

    public async Task<Dictionary<string, SealedSecret>> ExportForAsync(string brainId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        host.RequireNotAppCaller();
        if (host.State.Secrets.Count == 0) { return new(StringComparer.Ordinal); }
        var reSealed = new Dictionary<string, SealedSecret>(host.State.Secrets.Count, StringComparer.Ordinal);
        foreach (var (name, secret) in host.State.Secrets)
        {
            reSealed[name] = await host.Sealer.Seal(brainId, name, host.Sealer.Open(secret));
        }

        return reSealed;
    }

    public async Task<ConnectionView> ImportAsync(
        string authMethodId,
        string? account,
        Dictionary<string, SealedSecret> secrets,
        ConnectionStatus status,
        string? detail)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        host.RequireNotAppCaller();
        await RequireAuthMethodAsync("Import", authMethodId);
        var next = host.State with
        {
            AuthMethodId = authMethodId,
            Account = account,
            Secrets = new Dictionary<string, SealedSecret>(secrets, StringComparer.Ordinal),
            Status = status,
            Detail = detail,
        };
        Signal fact = status switch
        {
            ConnectionStatus.Connected => new ConnectionConnected(host.Address.ConnectorId, host.Address.ConnectionId, authMethodId, account),
            ConnectionStatus.Expired => new ConnectionExpired(host.Address.ConnectorId, host.Address.ConnectionId),
            ConnectionStatus.Failing => new ConnectionFailing(host.Address.ConnectorId, host.Address.ConnectionId, detail ?? ""),
            _ => new ConnectionDisconnected(host.Address.ConnectorId, host.Address.ConnectionId),
        };
        await host.RecordAsync(next, fact);
        return View();
    }

    public Task ShareIntoAsync(string brainId, string app) => AddRecipientAsync(SharedRecipient.ForApp(brainId, app));
    public Task UnshareFromAsync(string brainId, string app) => RemoveRecipientAsync(SharedRecipient.ForApp(brainId, app));
    public bool IsSharedInto(string brainId, string app) => host.State.IsSharedWith(SharedRecipient.ForApp(brainId, app));
    public Task ShareWithAsync(string principalId) => AddRecipientAsync(SharedRecipient.ForPrincipal(principalId));
    public Task UnshareWithAsync(string principalId) => RemoveRecipientAsync(SharedRecipient.ForPrincipal(principalId));
    public bool IsSharedWith(string principalId) => host.State.IsSharedWith(SharedRecipient.ForPrincipal(principalId));

    public async Task<T> UseCredentialAsync<T>(Func<Credential, CancellationToken, Task<T>> call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        ConnectionCredentialGuard.AssertZeroTokenReturnType<T>();
        if (host.State.Status == ConnectionStatus.Disconnected || host.State.Secrets.Count == 0)
        {
            throw new InvalidOperationException($"{host.Address.ConnectorId}/{host.Address.ConnectionId} is not connected.");
        }

        var credential = await OpenAsync();
        if (host.State.ExpiresAt is { } expiry && expiry <= host.Clock.GetUtcNow() + RefreshLead && credential.Refresh is not null)
        {
            credential = await RefreshCredentialAsync(credential, ct);
        }

        var result = await call(credential, ct);
        ConnectionCredentialGuard.AssertZeroTokenReturn(result, credential);
        return result;
    }

    public async Task MarkExpiredAsync(string detail)
    {
        var (next, fact) = host.State.Expire(host.Address.ConnectorId, host.Address.ConnectionId, detail);
        await host.RecordAsync(next, fact);
    }

    public async Task MarkFailingAsync(string detail)
    {
        var (next, fact) = host.State.Fail(host.Address.ConnectorId, host.Address.ConnectionId, detail);
        await host.RecordAsync(next, fact);
    }

    public Task<SealedSecret> SealSecretAsync(string name, string plaintext)
        => BrainSealed ? host.Sealer.Seal(host.Address.Brain.Value, name, plaintext) : Task.FromResult(host.Sealer.Seal(name, plaintext));

    public Task<string> OpenSecretAsync(SealedSecret secret)
        => BrainSeal.IsBrainSealed(secret) ? host.Sealer.Open(host.Address.Brain.Value, secret) : Task.FromResult(host.Sealer.Open(secret));

    private bool BrainSealed => host.State.Secrets.Values.Any(BrainSeal.IsBrainSealed);

    private async Task<ConnectionProbeResult> RunProbeAsync()
    {
        try { return await host.ProbeCredentialAsync(await OpenAsync(), CancellationToken.None); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return ConnectionProbeResult.Failing($"The connector probe failed ({error.GetType().Name}).");
        }
    }

    private async Task<Credential> RefreshCredentialAsync(Credential credential, CancellationToken ct)
    {
        OAuthGrant refreshed;
        try { refreshed = await host.RefreshOAuthGrantAsync(credential, ct); }
        catch (OAuthTokenExchangeException error) when (error.Failure == OAuthTokenFailure.ReconsentRequired)
        {
            await MarkExpiredAsync(error.Message);
            throw;
        }

        var access = await SealSecretAsync(AccessSecret, refreshed.AccessToken);
        var refresh = refreshed.RefreshToken is { } rotated
            ? await SealSecretAsync(RefreshSecret, rotated)
            : host.State.Secrets.TryGetValue(RefreshSecret, out var existing) ? existing : null;
        var secrets = new Dictionary<string, SealedSecret>(host.State.Secrets, StringComparer.Ordinal) { [AccessSecret] = access };
        if (refresh is not null) { secrets[RefreshSecret] = refresh; }
        var (next, fact) = host.State.UpdateSecrets(host.Address.ConnectorId, host.Address.ConnectionId, secrets, refreshed.ExpiresAt);
        await host.RecordAsync(next, fact);
        await host.OnCredentialRotatedAsync();
        return await OpenAsync();
    }

    private async Task<Credential> OpenAsync()
    {
        string? value = null, refresh = null;
        foreach (var (name, secret) in host.State.Secrets)
        {
            var opened = await OpenSecretAsync(secret);
            if (name is ValueSecret or AccessSecret) { value = opened; } else if (name == RefreshSecret) { refresh = opened; }
        }

        return new(value ?? throw new InvalidOperationException("The connection holds no credential."), refresh);
    }

    private async Task AddRecipientAsync(SharedRecipient recipient)
    {
        var (next, fact) = host.State.Share(host.Address.ConnectorId, host.Address.ConnectionId, recipient.Value);
        if (!ReferenceEquals(next, host.State)) { await host.RecordAsync(next, fact); }
    }

    private async Task RemoveRecipientAsync(SharedRecipient recipient)
    {
        var (next, fact) = host.State.Unshare(host.Address.ConnectorId, host.Address.ConnectionId, recipient.Value);
        if (!ReferenceEquals(next, host.State)) { await host.RecordAsync(next, fact); }
    }

    private Task RequireAuthMethodAsync(string operation, string authMethodId)
        => host.CheckRulesAsync(operation, new AuthMethodIsOffered(host.Address.ConnectorId, authMethodId, host.Connector.AuthMethods.Contains(authMethodId, StringComparer.Ordinal)));
}
