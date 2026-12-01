using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Integrations;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.Linear.Webhook;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Linear;

// One delivery to a workspace connection's hook, with Linear-Signature for the connection's own secret.
[GenerateSerializer, Alias("linear.hook-delivery")]
internal sealed record LinearHookDelivery(
    [property: Id(0)] string Hook,
    [property: Id(1)] string DeliveryId,
    [property: Id(2)] byte[] Body,
    [property: Id(3)] string? Signature);

// Reached only by the Linear module acting as itself (or the kernel): the hooks route, the hooks refresher, and a workspace
// handing the brain's Linear MCP tools to another. Any other caller is refused.
[DigitalBrain.Contracts.NeuronAlias("linear.inbound"), DigitalBrain.Contracts.DefaultNeuronType(LinearModule.ManifestName)]
internal interface ILinearInbound
{
    // A delivery to this connection's hook: checked against its own sealed secret and freshness, deduped and applied.
    Task<WebhookOutcome> AcceptHook(LinearHookDelivery delivery, CancellationToken cancellationToken = default);

    // Registers the hook under the current public URL (again when force is set or the URL changed), then catches up once.
    Task RefreshHook(bool force);

    // Binds connection/mcp/linear to this workspace's token, when it is connected (another workspace was disconnected).
    Task RebindMcp();

    // Tries again to revoke a disconnected workspace's grant at Linear.
    Task RetryRevoke();
}

// One Linear workspace, keyed {brain}/connection/linear/{id}. Signs in with OAuth (PKCE, actor=app, so writes through the
// Linear MCP tools act as the IntoChat app): brokered by IntoChat Cloud on a linked desktop, otherwise on this kernel's own
// callback; or with a personal API key. Observes issues and comments through an organization webhook it creates for its own
// hook and secret, and catches up once with a since-query after a start, a reconnect or a new hook. Nothing polls.
[DigitalBrain.Neurons.Neuron(LinearModule.ManifestName, State = "linear")]
internal sealed class LinearWorkspaceNeuron : ConnectionNeuron<LinearWorkspaceState>, ILinearWorkspace, ILinearInbound
{
    internal const string SignInTimerName = "linear.sign-in";
    internal const string HookSecretName = "hook";
    internal const string VerifierSecretName = "oauth-verifier";
    internal const int MaxIssues = 256;
    internal const int MaxProcessedDeliveries = 512;
    // The first sync loads what changed recently without announcing it.
    internal static readonly TimeSpan SeedWindow = TimeSpan.FromDays(7);
    // While a brokered sign-in is pending, the connection asks the cloud whether the browser came back this often, and only
    // until the sign-in lapses (ten minutes at most). It is the one wait on a person, not a poll of Linear's data.
    internal static readonly TimeSpan SignInCheck = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan LongestSignIn = TimeSpan.FromMinutes(10);
    internal const string RevokeReminderName = "linear.revoke";
    // How long to wait before trying a failed revocation again: a minute, growing to six hours, and never giving up.
    internal static TimeSpan RevokeRetryAfter(int attempts) => TimeSpan.FromMinutes(Math.Min(360, Math.Pow(5, Math.Min(attempts, 6)) / 5));

    private readonly ILinearApi _api;
    private bool _brokeredSignIn;

    public LinearWorkspaceNeuron(ILinearApi api) => _api = api;

    private LinearOptions Options => (ServiceProvider?.GetService(typeof(IOptions<LinearOptions>)) as IOptions<LinearOptions>)?.Value ?? new LinearOptions();

    private IIntegrationCloudBroker? Broker => ServiceProvider?.GetService(typeof(IIntegrationCloudBroker)) as IIntegrationCloudBroker;

    private string SubjectOf(string issueId) => $"linear:{Snapshot.OrganizationId}:issue:{issueId}";

    protected override Task Activated(CancellationToken cancellationToken)
    {
        if (Snapshot.PendingSignInState is not null) { Context.Timers.Start(SignInTimerName, SignInCheck, SignInCheck); }
        return Task.CompletedTask;
    }

    protected override Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        Context.Timers.Stop(SignInTimerName);
        return base.OnDeactivate(cause, cancellationToken);
    }

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (string.Equals(name, SignInTimerName, StringComparison.Ordinal))
        {
            await TryCompleteSignInAsync(cancellationToken).ConfigureAwait(true);
            return;
        }

        if (string.Equals(name, RevokeReminderName, StringComparison.Ordinal))
        {
            await RetryRevokeAsync().ConfigureAwait(true);
            return;
        }

        await base.OnReminder(name, cancellationToken).ConfigureAwait(true);
    }

    // An OAuth grant proves the workspace at once; an API key is proved in OnConnectedAsync.
    protected override async Task<OAuthGrant> AcceptGrantAsync(OAuthGrant grant)
    {
        var identity = await _api.ReadIdentityAsync(grant.AccessToken, CancellationToken.None).ConfigureAwait(true);
        // Which client secret can later revoke this grant: the cloud's for a brokered sign-in, this kernel's otherwise.
        await SaveQuietly(WithIdentity(identity) with { BrokeredGrant = _brokeredSignIn }).ConfigureAwait(true);
        return grant;
    }

    protected override async Task OnConnectedAsync()
    {
        if (string.IsNullOrWhiteSpace(Snapshot.OrganizationId))
        {
            try
            {
                var identity = await UseCredentialAsync((credential, ct) => _api.ReadIdentityAsync(credential.Value, ct), CancellationToken.None).ConfigureAwait(true);
                await SaveQuietly(WithIdentity(identity)).ConfigureAwait(true);
            }
            catch (Exception error) when (error is LinearAccessDeniedException or HttpRequestException or JsonException or KeyNotFoundException)
            {
                await SaveQuietly(Snapshot with { Secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal) }).ConfigureAwait(true);
                await MarkFailing(error is LinearAccessDeniedException ? error.Message : "Linear could not be reached to confirm the workspace.").ConfigureAwait(true);
                return;
            }
        }

        await LinearMcpSync.SyncAsync(Id.Brain, Options.McpUrl, UseCredentialAsync, Get<IConnection>, GetLogger()).ConfigureAwait(true);
        await RefreshHookAsync(force: true).ConfigureAwait(true);
    }

    public Task RefreshHook(bool force)
    {
        RequireModule("refreshes the hook of");
        return RefreshHookAsync(force);
    }

    public Task RebindMcp()
    {
        RequireModule("rebinds the Linear MCP tools to");
        return Snapshot.Status == ConnectionStatus.Connected
            ? LinearMcpSync.SyncAsync(Id.Brain, Options.McpUrl, UseCredentialAsync, Get<IConnection>, GetLogger())
            : Task.CompletedTask;
    }

    public Task RetryRevoke()
    {
        RequireModule("revokes the grant of");
        return RetryRevokeAsync();
    }

    // The inbound faces are the module's: an app, an agent or a person of the brain cannot inject a delivery or flip a hook.
    private void RequireModule(string act)
    {
        if (Context.Caller?.Actor is not (Actor.Kernel or Actor.Module { Id: LinearModule.ManifestName }))
        { throw new UnauthorizedAccessException($"Only the platform {act} connection linear/{Key.Connection}."); }
    }

    // Keeps the organization webhook pointed at this kernel's public URL, then catches up once with a since-query.
    private async Task RefreshHookAsync(bool force)
    {
        if (Snapshot.Status != ConnectionStatus.Connected || Snapshot.OrganizationId.Length == 0) { return; }
        try
        {
            if (ServiceProvider?.GetService(typeof(PublicIngress)) is PublicIngress ingress)
            {
                await EnsureHookIdAsync().ConfigureAwait(true);
                ingress.Demand();
                if (ingress.BaseUrl is { } baseUrl)
                {
                    var url = WebhookRoutes.UrlFor(baseUrl, LinearModule.ManifestName, Snapshot.HookId!);
                    if (force || !string.Equals(Snapshot.HookUrl, url.AbsoluteUri, StringComparison.Ordinal))
                    {
                        await RegisterHookAsync(url).ConfigureAwait(true);
                    }
                }
            }

            await CatchUpAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (LinearAccessDeniedException error) { await MarkExpired(error.Message).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GetLogger().LogWarning(error, "Refreshing the hook of {ConnectionKey} failed; the next start or URL change tries again.", FullKey);
        }
    }

    private async Task EnsureHookIdAsync()
    {
        if (Snapshot.HookId is { Length: > 0 } && Snapshot.Secrets.ContainsKey(HookSecretName)) { return; }
        var hook = WebhookRoutes.NewHook();
        var secrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal)
        {
            [HookSecretName] = await SealSecretAsync(HookSecretName, WebhookRoutes.NewSecret()).ConfigureAwait(true),
        };
        await SaveQuietly(Snapshot with { Secrets = secrets, HookId = hook, HookUrl = null }).ConfigureAwait(true);
        await LinearHookIndex.AddHookAsync(ServiceProvider, FullKey, hook).ConfigureAwait(true);
    }

    private async Task RegisterHookAsync(Uri url)
    {
        var secret = await OpenSecretAsync(Snapshot.Secrets[HookSecretName]).ConfigureAwait(true);
        var webhookId = await UseCredentialAsync<string?>(async (credential, ct) =>
            Snapshot.WebhookId is { } existing && await _api.UpdateWebhookAsync(credential.Value, existing, url, secret, ct).ConfigureAwait(true)
                ? existing
                : await _api.CreateWebhookAsync(credential.Value, url, secret, ct).ConfigureAwait(true),
            CancellationToken.None).ConfigureAwait(true);
        if (webhookId is null)
        {
            GetLogger().LogWarning("Linear refused a webhook for {ConnectionKey}: live updates need a workspace admin's sign-in.", FullKey);
        }

        await SaveQuietly(Snapshot with { WebhookId = webhookId, HookUrl = webhookId is null ? null : url.AbsoluteUri }).ConfigureAwait(true);
    }

    public async Task<string?> BeginSignIn(CancellationToken cancellationToken = default)
    {
        RequireOwnBrain();
        if (!string.Equals(Options.SignIn, LinearOptions.CloudBrokerSignIn, StringComparison.Ordinal)
            || Broker is not { } broker || !await broker.IsAvailableAsync(cancellationToken).ConfigureAwait(true))
        {
            return null;
        }

        var verifier = System.Buffers.Text.Base64Url.EncodeToString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var challenge = System.Buffers.Text.Base64Url.EncodeToString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier)));
        var scopes = LinearModule.Connector.OAuthMethods[0].Scopes;
        var start = await broker.StartOAuthAsync(LinearModule.ManifestName, new BrokerOAuthStartRequest(challenge, "S256", scopes), cancellationToken).ConfigureAwait(true);
        var secrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal)
        {
            [VerifierSecretName] = await SealSecretAsync(VerifierSecretName, verifier).ConfigureAwait(true),
        };
        var now = Context.Time.GetUtcNow();
        var lapses = start.ExpiresAt > now && start.ExpiresAt < now + LongestSignIn ? start.ExpiresAt : now + LongestSignIn;
        await SaveQuietly(Snapshot with { Secrets = secrets, PendingSignInState = start.State, PendingSignInExpiresAt = lapses }).ConfigureAwait(true);
        Context.Timers.Start(SignInTimerName, SignInCheck, SignInCheck);
        return start.AuthorizeUrl;
    }

    // The browser finished at the cloud: exchange the held verifier for the tokens and connect. Until then the cloud answers
    // "not yet"; after the sign-in lapses the connection forgets it.
    internal async Task<bool> TryCompleteSignInAsync(CancellationToken cancellationToken)
    {
        if (Snapshot.PendingSignInState is not { } state || !Snapshot.Secrets.TryGetValue(VerifierSecretName, out var sealedVerifier) || Broker is not { } broker)
        {
            Context.Timers.Stop(SignInTimerName);
            return false;
        }

        if (Snapshot.PendingSignInExpiresAt is not { } lapses || Context.Time.GetUtcNow() >= lapses)
        {
            await ForgetSignInAsync().ConfigureAwait(true);
            return false;
        }

        BrokerTokens? tokens;
        try
        {
            var verifier = await OpenSecretAsync(sealedVerifier).ConfigureAwait(true);
            tokens = await broker.CompleteOAuthAsync(LinearModule.ManifestName, new BrokerOAuthCompleteRequest(state, verifier), cancellationToken).ConfigureAwait(true);
        }
        catch (HttpRequestException error) when (error.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound)
        {
            GetLogger().LogWarning(error, "IntoChat Cloud refused the Linear sign-in of {ConnectionKey}; start it again.", FullKey);
            await ForgetSignInAsync().ConfigureAwait(true);
            return false;
        }
        catch (HttpRequestException) { return false; }

        if (tokens is null) { return false; }
        await ForgetSignInAsync().ConfigureAwait(true);
        DateTimeOffset? expiresAt = tokens.ExpiresIn is > 0 ? Context.Time.GetUtcNow().AddSeconds(tokens.ExpiresIn.Value) : null;
        // Reset however AcceptGrant ends (ReadIdentityAsync may throw), so a later local grant is never taken for a brokered one.
        _brokeredSignIn = true;
        try
        {
            await AcceptGrant(new OAuthGrant("oauth", tokens.AccessToken, tokens.RefreshToken, expiresAt, tokens.Scope ?? "", null, "{}")).ConfigureAwait(true);
        }
        finally { _brokeredSignIn = false; }

        return true;
    }

    private async Task ForgetSignInAsync()
    {
        Context.Timers.Stop(SignInTimerName);
        var secrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal);
        secrets.Remove(VerifierSecretName);
        await SaveQuietly(Snapshot with { Secrets = secrets, PendingSignInState = null, PendingSignInExpiresAt = null }).ConfigureAwait(true);
    }

    // A desktop holds no Linear client secret: with a cloud link it refreshes through the broker, else as a public PKCE client.
    protected override async Task<OAuthGrant> RefreshAsync(Credential credential, CancellationToken ct)
    {
        if (credential.Refresh is { } refresh && Broker is { } broker && await broker.IsAvailableAsync(ct).ConfigureAwait(true))
        {
            BrokerTokens token;
            try { token = await broker.RefreshTokenAsync(LinearModule.ManifestName, refresh, ct).ConfigureAwait(true); }
            // 400 is Linear refusing the refresh token; a 401 is the device link, not this connection, so it only retries later.
            catch (HttpRequestException error) when (error.StatusCode is System.Net.HttpStatusCode.BadRequest)
            { throw new OAuthTokenExchangeException(OAuthTokenFailure.ReconsentRequired); }
            catch (HttpRequestException) { throw new OAuthTokenExchangeException(OAuthTokenFailure.Unavailable); }
            DateTimeOffset? expiresAt = token.ExpiresIn is > 0 ? Context.Time.GetUtcNow().AddSeconds(token.ExpiresIn.Value) : null;
            return new OAuthGrant(Snapshot.AuthMethodId, token.AccessToken, token.RefreshToken, expiresAt, token.Scope ?? "", null, "{}");
        }

        return await base.RefreshAsync(credential, ct).ConfigureAwait(true);
    }

    // A refreshed OAuth token re-binds the Linear MCP connection, so it never holds a lapsed bearer.
    protected override Task OnCredentialRotatedAsync()
        => LinearMcpSync.SyncAsync(Id.Brain, Options.McpUrl, UseCredentialAsync, Get<IConnection>, GetLogger());

    protected override async Task OnDisconnectedAsync()
    {
        Context.Timers.Stop(SignInTimerName);
        if (Snapshot.WebhookId is { } webhookId)
        {
            try
            {
                await UseCredentialAsync<bool>(async (credential, ct) =>
                {
                    await _api.DeleteWebhookAsync(credential.Value, webhookId, ct).ConfigureAwait(true);
                    return true;
                }, CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                GetLogger().LogWarning(error, "Deleting the Linear webhook of {ConnectionKey} failed; the hooks route no longer knows it.", FullKey);
            }
        }

        if (Snapshot.HookId is { Length: > 0 } hook) { await LinearHookIndex.RemoveHookAsync(ServiceProvider, FullKey, hook).ConfigureAwait(true); }

        // The brain's Linear MCP tools may hold this workspace's token: they are unbound first, then handed to a workspace still
        // connected, so they never keep a removed workspace's token.
        await LinearMcpSync.ReleaseAsync(Id.Brain, Key.Connection, Context.Get<IConnectionCatalog>, Get<IConnection>, RebindAsync, GetLogger()).ConfigureAwait(true);

        // An OAuth grant (admin-scoped) is revoked at Linear, not just forgotten here. A personal API key is the person's to
        // revoke in Linear; Linear offers no API for it. A grant still waiting from an earlier disconnect stays queued beside it.
        var access = Snapshot.Secrets.GetValueOrDefault(AccessSecretName);
        var refresh = Snapshot.Secrets.GetValueOrDefault(RefreshSecretName);
        var secrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal);
        secrets.Remove(HookSecretName);
        var oauth = string.Equals(Snapshot.AuthMethodId, "oauth", StringComparison.Ordinal) && access is not null;
        await SaveQuietly(Snapshot with
        {
            Secrets = secrets,
            HookId = null,
            HookUrl = null,
            WebhookId = null,
            PendingRevokes = oauth
                ? [.. Snapshot.PendingRevokes, new PendingRevoke(access!, refresh, Snapshot.BrokeredGrant, 0, Context.Time.GetUtcNow(), Workspace: Snapshot.OrganizationName)]
                : Snapshot.PendingRevokes,
            BrokeredGrant = false,
        }).ConfigureAwait(true);
        if (Snapshot.PendingRevokes.Length > 0) { await RetryRevokeAsync().ConfigureAwait(true); }
    }

    // Revokes every held grant at Linear. A grant leaves the queue only once Linear took its revocation; the rest stay sealed (apart
    // from Secrets, which a disconnect clears), the workspace is listed for the next start, a durable reminder tries again, and the
    // Linear app says the revocation is still pending.
    private async Task RetryRevokeAsync()
    {
        var left = new List<PendingRevoke>();
        foreach (var held in Snapshot.PendingRevokes)
        {
            var pending = held;
            if (pending.Stopped)
            {
                left.Add(pending);
                continue;
            }

            var result = await RevokeOneAsync(pending).ConfigureAwait(true);
            // A refresh token Linear (or the cloud) confirmed revoked is never sent again: the cloud forgets its binding once it has
            // revoked it, so sending it again would answer not_grant_owner and stop a grant whose access token is still to go.
            if (result.RefreshRevoked) { pending = pending with { Refresh = null }; }
            switch (result.Outcome)
            {
                case LinearRevocation.Revoked:
                    GetLogger().LogInformation("Linear revoked a grant of the disconnected workspace {ConnectionKey}.", FullKey);
                    break;
                case LinearRevocation.NotGrantOwner:
                    GetLogger().LogWarning("IntoChat Cloud holds no binding of a grant of {ConnectionKey} to this brain and will not revoke it; it is left for the person to revoke in Linear.", FullKey);
                    left.Add(pending with { Stopped = true, NoClient = false });
                    break;
                case var outcome:
                    left.Add(pending with { Attempts = pending.Attempts + 1, NoClient = outcome == LinearRevocation.NoClient });
                    break;
            }
        }

        var retrying = left.Where(static p => !p.Stopped).ToArray();
        await SaveQuietly(Snapshot with { PendingRevokes = [.. left] }).ConfigureAwait(true);
        await LinearHookIndex.ChangeRevokesAsync(ServiceProvider, FullKey, pending: retrying.Length > 0).ConfigureAwait(true);
        if (retrying.Length == 0)
        {
            await Context.Reminders.Stop(RevokeReminderName).ConfigureAwait(true);
            return;
        }

        var after = RevokeRetryAfter(retrying.Min(static p => p.Attempts));
        GetLogger().LogWarning("Linear has not revoked {Count} grant(s) of the disconnected workspace {ConnectionKey} yet; trying again in {After}.",
            retrying.Length, FullKey, after);
        await Context.Reminders.Start(RevokeReminderName, after, after).ConfigureAwait(true);
    }

    // A brokered grant is revoked by IntoChat Cloud, which holds the client secret; one this kernel signed in is revoked here as
    // the OAuth client (its public client id, and the secret where this kernel holds it). The refresh token goes first.
    private async Task<LinearRevokeResult> RevokeOneAsync(PendingRevoke pending)
    {
        var refreshRevoked = false;
        try
        {
            var access = await OpenSecretAsync(pending.Access).ConfigureAwait(true);
            var refresh = pending.Refresh is { } sealedRefresh ? await OpenSecretAsync(sealedRefresh).ConfigureAwait(true) : null;
            if (pending.Brokered)
            {
                if (Broker is not { } broker || !await broker.IsAvailableAsync().ConfigureAwait(true)) { return new(LinearRevocation.Failed, false); }
                if (refresh is { Length: > 0 })
                {
                    var refreshed = await broker.RevokeTokenAsync(LinearModule.ManifestName, new BrokerTokenRevokeRequest(refresh, "refresh_token")).ConfigureAwait(true);
                    if (refreshed != BrokerRevocation.Revoked) { return new(Of(refreshed), false); }
                    await ForgetRefreshAsync(pending).ConfigureAwait(true);
                    refreshRevoked = true;
                }

                return new(Of(await broker.RevokeTokenAsync(LinearModule.ManifestName, new BrokerTokenRevokeRequest(access, "access_token")).ConfigureAwait(true)), refreshRevoked);
            }

            if (await ClientAsync().ConfigureAwait(true) is not { } client)
            {
                GetLogger().LogWarning("No Linear client id is configured, so the grant of {ConnectionKey} cannot be revoked yet.", FullKey);
                return new(LinearRevocation.NoClient, false);
            }

            return await _api.RevokeAsync(client.Id, client.Secret, access, refresh, () => ForgetRefreshAsync(pending), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GetLogger().LogWarning(error, "Revoking a Linear grant of {ConnectionKey} failed.", FullKey);
            return new(LinearRevocation.Failed, refreshRevoked);
        }
    }

    // Persists that a pending grant's refresh token is revoked before its access token is sent, so a kernel that stops in between
    // never sends the refresh token again on restart (the cloud would answer not_grant_owner and the grant would stop).
    private async Task ForgetRefreshAsync(PendingRevoke pending)
    {
        var index = Array.IndexOf(Snapshot.PendingRevokes, pending);
        if (index < 0) { return; }
        PendingRevoke[] revokes = [.. Snapshot.PendingRevokes];
        revokes[index] = pending with { Refresh = null };
        await SaveQuietly(Snapshot with { PendingRevokes = revokes }).ConfigureAwait(true);
    }

    private static LinearRevocation Of(BrokerRevocation answer) => answer switch
    {
        BrokerRevocation.Revoked => LinearRevocation.Revoked,
        BrokerRevocation.NotGrantOwner => LinearRevocation.NotGrantOwner,
        _ => LinearRevocation.Failed,
    };

    // The linear Integration's OAuth client as this kernel holds it: the public client id, and the secret only where it is configured.
    private async Task<(string Id, string? Secret)?> ClientAsync()
    {
        if (ServiceProvider?.GetService(typeof(IModuleIntegrations<LinearModule>)) is not IModuleIntegrations<LinearModule> integrations) { return null; }
        var handle = integrations.Get(LinearModule.ManifestName);
        var snapshot = await handle.ReadAsync().ConfigureAwait(true);
        if (!snapshot.Settings.TryGetValue(LinearModule.ClientIdField, out var id) || string.IsNullOrWhiteSpace(id)) { return null; }
        string? secret = null;
        if (snapshot.Status != IntegrationStatus.Unconfigured)
        {
            try { secret = await handle.ReadSecretAsync(LinearModule.ClientSecretField).ConfigureAwait(true); }
            catch (KeyNotFoundException) { secret = null; }
        }

        return (id.Trim(), string.IsNullOrWhiteSpace(secret) ? null : secret);
    }

    // Another connected workspace of this brain binds the Linear MCP tools to its own token, asked as the Linear module.
    private async Task RebindAsync(string connectionId)
    {
        var edge = ServiceProvider?.GetService(typeof(DigitalBrain.Access.EdgeAuthority)) as DigitalBrain.Access.EdgeAuthority;
        var id = new NeuronId(Id.Brain, LinearModule.ManifestName, $"connection/{LinearModule.ManifestName}/{connectionId}");
        using (edge?.Enter(edge.Module(LinearModule.ManifestName, Id.Brain)))
        {
            var target = ServiceProvider?.GetService(typeof(INeuronProxies)) is INeuronProxies proxies
                ? proxies.Get<ILinearInbound>(id)
                : Get<ILinearInbound>(id);
            await target.RebindMcp().ConfigureAwait(true);
        }
    }

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        try
        {
            var identity = await _api.ReadIdentityAsync(credential.Value, ct).ConfigureAwait(true);
            return !string.IsNullOrWhiteSpace(Snapshot.OrganizationId) && identity.OrganizationId != Snapshot.OrganizationId
                ? ConnectionProbeResult.Failing("The credential now belongs to another Linear workspace. Connect Linear again.")
                : ConnectionProbeResult.Connected($"Connected to {identity.OrganizationName}.");
        }
        catch (LinearAccessDeniedException error) { return ConnectionProbeResult.Expired(error.Message); }
    }

    public async Task<WebhookOutcome> AcceptHook(LinearHookDelivery delivery, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        RequireOwnBrain();
        RequireModule("delivers a webhook to");
        if (Snapshot.Status != ConnectionStatus.Connected || !string.Equals(delivery.Hook, Snapshot.HookId, StringComparison.Ordinal)
            || !Snapshot.Secrets.TryGetValue(HookSecretName, out var sealedSecret))
        {
            return WebhookOutcome.Unknown;
        }

        var secret = await OpenSecretAsync(sealedSecret).ConfigureAwait(true);
        if (!WebhookSignature.Holds(WebhookScheme.Linear, delivery.Signature, delivery.Body, WebhookSignature.SecretBytes(secret)))
        {
            return WebhookOutcome.Refused;
        }

        LinearWebhookEvent? receipt;
        try
        {
            using var document = JsonDocument.Parse(delivery.Body, new JsonDocumentOptions { MaxDepth = 32 });
            if (!LinearWebhookPayload.Fresh(document.RootElement, Context.Time.GetUtcNow())) { return WebhookOutcome.Refused; }
            receipt = LinearWebhookPayload.Parse(delivery.DeliveryId, document.RootElement);
        }
        catch (JsonException) { return WebhookOutcome.BadRequest; }

        if (receipt is null) { return WebhookOutcome.Ignored; }
        try
        {
            return await AcceptLinearEvent(receipt).ConfigureAwait(true) ? WebhookOutcome.Accepted : WebhookOutcome.Duplicate;
        }
        catch (UnauthorizedAccessException) { return WebhookOutcome.Refused; }
    }

    internal async Task<bool> AcceptLinearEvent(LinearWebhookEvent receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.Delivery);
        if (Snapshot.Status != ConnectionStatus.Connected) { return false; }
        if (!string.Equals(receipt.OrganizationId, Snapshot.OrganizationId, StringComparison.Ordinal))
        { throw new UnauthorizedAccessException($"The delivery does not address connection linear/{Key.Connection}."); }
        if (Snapshot.ProcessedDeliveries.Contains(receipt.Delivery, StringComparer.Ordinal)) { return false; }

        var deliveries = Snapshot.ProcessedDeliveries.Append(receipt.Delivery).TakeLast(MaxProcessedDeliveries).ToArray();
        var now = Context.Time.GetUtcNow();
        var (issues, signal) = Apply(Snapshot.Issues, receipt, now);
        await SaveQuietly(Snapshot with { Issues = issues, ProcessedDeliveries = deliveries, LastWebhookAt = now }).ConfigureAwait(true);
        if (signal is not null) { await PublishAsync(signal).ConfigureAwait(true); }
        return true;
    }

    public Task<LinearWorkspaceView> ReadWorkspace() => Task.FromResult(View());

    public Task<LinearIssueSnapshot[]> ReadIssues()
    {
        RequireOwnBrain();
        return Task.FromResult(Snapshot.Status == ConnectionStatus.Connected ? Snapshot.Issues : []);
    }

    public async Task<LinearWorkspaceView> Sync(CancellationToken cancellationToken = default)
    {
        RequireOwnBrain();
        if (Snapshot.Status != ConnectionStatus.Connected) { throw new InvalidOperationException("Connect Linear before syncing it."); }
        await CatchUpAsync(cancellationToken).ConfigureAwait(true);
        return View();
    }

    // One-shot since-query (Linear has no redelivery): what changed since the last delivery or catch-up, through the same
    // reducer. It runs after a start, a reconnect, a new hook or a person's Sync, never on a timer.
    internal async Task CatchUpAsync(CancellationToken cancellationToken)
    {
        if (Snapshot.Status != ConnectionStatus.Connected || Snapshot.OrganizationId.Length == 0) { return; }
        var now = Context.Time.GetUtcNow();
        var seeding = Snapshot.IssuesSyncedAt is null;
        var issuesSince = Snapshot.IssuesSyncedAt ?? now - SeedWindow;
        var commentsSince = Snapshot.CommentsSyncedAt ?? now;
        var (issues, comments) = await UseCredentialAsync(async (credential, ct) =>
            (await _api.ListIssuesUpdatedSinceAsync(credential.Value, issuesSince, ct).ConfigureAwait(true),
             seeding ? [] : await _api.ListCommentsCreatedSinceAsync(credential.Value, commentsSince, ct).ConfigureAwait(true)),
            cancellationToken).ConfigureAwait(true);

        var observed = Snapshot.Issues;
        var signals = new List<Signal>();
        foreach (var issue in issues.OrderBy(static issue => issue.UpdatedAt))
        {
            var previous = observed.FirstOrDefault(known => known.Id == issue.Id);
            if (previous is not null && previous.UpdatedAt >= issue.UpdatedAt) { continue; }
            observed = Upsert(observed, issue);
            if (!seeding)
            {
                var action = previous is null && issue.CreatedAt is { } created && created > issuesSince ? "create" : "update";
                signals.Add(IssueSignal(issue, action));
            }
        }

        if (!seeding)
        {
            signals.AddRange(comments.OrderBy(static comment => comment.CreatedAt).Select(comment =>
                (Signal)new LinearCommentAdded(comment.Id, comment.IssueId, comment.Identifier, comment.Author, SubjectOf(comment.IssueId), comment.Url)));
        }

        // The cursors advance to what Linear reported, never to this clock, so an update stamped slightly behind is not lost.
        var issuesCursor = issues.Length == 0 ? (seeding ? now : issuesSince) : issues.Max(static issue => issue.UpdatedAt);
        var commentsCursor = comments.Length == 0 ? commentsSince : comments.Max(static comment => comment.CreatedAt);
        await SaveQuietly(Snapshot with { Issues = observed, IssuesSyncedAt = issuesCursor, CommentsSyncedAt = commentsCursor }).ConfigureAwait(true);
        foreach (var signal in signals) { await PublishAsync(signal).ConfigureAwait(true); }
    }

    internal (LinearIssueSnapshot[] Issues, Signal? Signal) Apply(LinearIssueSnapshot[] issues, LinearWebhookEvent receipt, DateTimeOffset now)
    {
        if (receipt.Type == "Comment")
        {
            return receipt.Action == "create" && receipt.CommentId is { } commentId && receipt.IssueId is { } commented
                ? (issues, new LinearCommentAdded(commentId, commented, receipt.Identifier ?? issues.FirstOrDefault(i => i.Id == commented)?.Identifier ?? "",
                    receipt.CommentAuthor ?? "", SubjectOf(commented), receipt.Url ?? ""))
                : (issues, null);
        }

        if (receipt.Type != "Issue" || receipt.IssueId is not { } issueId) { return (issues, null); }
        if (receipt.Action == "remove")
        {
            var removed = issues.FirstOrDefault(i => i.Id == issueId);
            return ([.. issues.Where(i => i.Id != issueId)], IssueSignal(removed ?? new LinearIssueSnapshot(issueId, receipt.Identifier ?? "", receipt.Title ?? "", receipt.Url ?? "", receipt.State ?? "", null, receipt.Team, now), "remove"));
        }

        var snapshot = new LinearIssueSnapshot(issueId, receipt.Identifier ?? "", receipt.Title ?? "", receipt.Url ?? "", receipt.State ?? "",
            receipt.Assignee, receipt.Team, receipt.UpdatedAt ?? now, receipt.Priority);
        return (Upsert(issues, snapshot), IssueSignal(snapshot, receipt.Action));
    }

    private LinearIssueChanged IssueSignal(LinearIssueSnapshot issue, string action)
        => new(issue.Id, issue.Identifier, action, issue.UpdatedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
            SubjectOf(issue.Id), issue.Title, issue.Url, issue.State, issue.Assignee, issue.Team);

    // The newest MaxIssues issues by update time.
    private static LinearIssueSnapshot[] Upsert(LinearIssueSnapshot[] issues, LinearIssueSnapshot issue)
        => [.. issues.Where(known => known.Id != issue.Id).Append(issue).OrderByDescending(static known => known.UpdatedAt).Take(MaxIssues)];

    private LinearWorkspaceState WithIdentity(LinearIdentity identity)
    {
        var changed = !string.Equals(identity.OrganizationId, Snapshot.OrganizationId, StringComparison.Ordinal);
        var basis = changed ? Snapshot with { Issues = [], ProcessedDeliveries = [], IssuesSyncedAt = null, CommentsSyncedAt = null, LastWebhookAt = null } : Snapshot;
        return basis with
        {
            OrganizationId = identity.OrganizationId,
            OrganizationName = identity.OrganizationName,
            UrlKey = identity.UrlKey,
            ViewerName = identity.ViewerName,
            Account = identity.OrganizationName,
        };
    }

    private LinearWorkspaceView View() => new(
        Key.Connection,
        Snapshot.Status == ConnectionStatus.Connected,
        Snapshot.OrganizationName.Length > 0 ? Snapshot.OrganizationName : null,
        Snapshot.UrlKey.Length > 0 ? Snapshot.UrlKey : null,
        Snapshot.ViewerName.Length > 0 ? Snapshot.ViewerName : null,
        Snapshot.Issues.Length,
        Snapshot.IssuesSyncedAt,
        Snapshot.LastWebhookAt,
        Snapshot.PendingRevokes.Any(static p => !p.Stopped && !p.NoClient),
        [.. Snapshot.PendingRevokes.Where(static p => p.Stopped || p.NoClient).Select(static p => p.Workspace).Distinct(StringComparer.Ordinal)]);

    private void RequireOwnBrain()
    {
        if (Context.Caller is not { } caller || (caller.Actor is not Actor.Kernel && caller.Brain.Value != Key.Brain))
        { throw new UnauthorizedAccessException($"Only the owning brain reaches connection linear/{Key.Connection}."); }
    }
}
