using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Hooks;
using IntoChat.OS.Modules.Integrations;
using IntoChat.OS.Modules.Linear.Webhook;
using IntoChat.OS.Modules.Mcp;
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

// Reached by the Linear module acting as itself (or the kernel) for webhook delivery/refresh, and by the owning brain's
// twin neurons and Linear app/settings for OAuth sign-in, sync, and GraphQL execution using the sealed credential.
[NeuronAlias("linear.inbound"), DefaultNeuronType(LinearModule.ManifestName)]
internal interface ILinearInbound
{
    // A delivery to this connection's hook: checked against its own sealed secret and freshness, deduped and applied.
    Task<WebhookOutcome> AcceptHook(LinearHookDelivery delivery, CancellationToken cancellationToken = default);

    // Registers the hook under the current public URL (again when force is set or the URL changed), then catches up once.
    Task RefreshHook(bool force);

    // Binds connection/mcp/linear to this workspace's token, when it is connected (another workspace was disconnected); true
    // when it bound.
    Task<bool> RebindMcp();

    // Tries again to revoke a disconnected workspace's grant at Linear.
    Task RetryRevoke();

    Task<string?> BeginSignIn(CancellationToken cancellationToken = default);

    Task<LinearConnectionView> Sync(CancellationToken cancellationToken = default);

    [ReadOnlyCall]
    Task<LinearConnectionView> ReadConnection(CancellationToken cancellationToken = default);

    Task<LinearIssueState?> CreateIssue(
        string teamKey,
        string title,
        string description,
        string? project,
        string? milestone,
        string? parentId,
        int priority,
        string[]? labels,
        CancellationToken ct = default);

    Task<LinearIssueState?> TransitionIssue(string issueKey, string statusName, CancellationToken ct = default);

    Task<LinearIssueState?> UpdateIssueSpec(string issueKey, string? title, string? description, string[]? addBlockedBy, CancellationToken ct = default);

    Task<LinearIssueState?> AssignIssue(string issueKey, string? userOrAgent, CancellationToken ct = default);

    Task<LinearCommentEntry?> CreateComment(string issueKey, string markdown, CancellationToken ct = default);

    Task<LinearMilestoneSummary?> EnsureMilestone(string projectSlug, string name, string description, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<LinearIssueState?> ReadIssue(string issueKey, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<LinearProjectState?> ReadProject(string projectSlug, CancellationToken ct = default);

    [ReadOnlyCall]
    Task<LinearTeamState?> ReadTeam(string teamKey, CancellationToken ct = default);
}

// One Linear workspace connection, keyed {brain}/connection/linear/{id}. Owns OAuth (PKCE, actor=app, cloud-brokered or loopback),
// personal API key vault sealing, webhook HMAC verification, and MCP binding, and routes inbound events/sync to the 1:1
// LinearTeamNeuron, LinearProjectNeuron, and LinearIssueNeuron aggregate twins.
[Neuron(LinearModule.ManifestName, State = "linear")]
internal sealed class LinearWorkspaceNeuron : HookedConnectionNeuron<LinearWorkspaceState>, ILinearInbound
{
    internal const string SignInTimerName = "linear.sign-in";
    internal const string VerifierSecretName = "oauth-verifier";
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

    private RemoteMcpBinding McpBinding => new(LinearModule.ManifestName, "connection/mcp/linear", Options.McpUrl, "Linear MCP", RemoteMcpBinding.AnyToken);

    private IIntegrationCloudBroker? Broker => ServiceProvider?.GetService(typeof(IIntegrationCloudBroker)) as IIntegrationCloudBroker;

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

        await McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Get<IConnection>, GetLogger()).ConfigureAwait(true);
        await RefreshHookAsync(force: true).ConfigureAwait(true);
    }

    public Task RefreshHook(bool force)
    {
        RequireModule("refreshes the hook of");
        return RefreshHookAsync(force);
    }

    public Task<bool> RebindMcp()
    {
        RequireModule("rebinds the Linear MCP tools to");
        return Snapshot.Status == ConnectionStatus.Connected
            ? McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Get<IConnection>, GetLogger())
            : Task.FromResult(false);
    }

    public Task RetryRevoke()
    {
        RequireModule("revokes the grant of");
        return RetryRevokeAsync();
    }

    private void RequireModule(string act)
    {
        if (Context.Caller?.Actor is not (Actor.Kernel or Actor.Module { Id: LinearModule.ManifestName }))
        { throw new UnauthorizedAccessException($"Only the platform {act} connection linear/{Key.Connection}."); }
    }

    protected override HookOwners Owners => LinearHookKeys.Owners;

    protected override HookFields Hook => new(Snapshot.HookId, Snapshot.HookUrl, Snapshot.ProcessedDeliveries);

    protected override bool CanHook => Snapshot.Status == ConnectionStatus.Connected && Snapshot.OrganizationId.Length > 0;

    protected override LinearWorkspaceState WithNewHook(IReadOnlyDictionary<string, SealedSecret> secrets, string hook)
        => Snapshot with { Secrets = secrets, HookId = hook, HookUrl = null };

    protected override Task CatchUpAsync() => CatchUpAsync(CancellationToken.None);

    protected override async Task<bool> RefreshFailedAsync(Exception error)
    {
        if (error is not LinearAccessDeniedException) { return false; }
        await MarkExpired(error.Message).ConfigureAwait(true);
        return true;
    }

    protected override async Task RegisterHookAsync(Uri url)
    {
        var secret = await OpenHookSecretAsync().ConfigureAwait(true);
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

    protected override async Task<OAuthGrant> RefreshAsync(Credential credential, CancellationToken ct)
        => credential.Refresh is { } refresh
            && await Broker.TryRefreshGrantAsync(LinearModule.ManifestName, Snapshot.AuthMethodId, refresh, Context.Time, ct).ConfigureAwait(true) is { } grant
                ? grant
                : await base.RefreshAsync(credential, ct).ConfigureAwait(true);

    protected override Task OnCredentialRotatedAsync()
        => McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Get<IConnection>, GetLogger());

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

        await ForgetHookAsync().ConfigureAwait(true);

        await McpBinding.ReleaseAsync(Id.Brain, Key.Connection, Context.Get<IConnectionCatalog>, Get<IConnection>, RebindAsync, GetLogger()).ConfigureAwait(true);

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
        await (retrying.Length > 0 ? LinearHookKeys.Owners.AddAsync(ServiceProvider, ILinearHookIndex.RevokesKey, FullKey)
            : LinearHookKeys.Owners.RemoveAsync(ServiceProvider, ILinearHookIndex.RevokesKey, FullKey)).ConfigureAwait(true);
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

    private async Task<bool> RebindAsync(string connectionId)
    {
        var id = LinearKeys.ConnectionId(Id.Brain, connectionId);
        using (Owners.AsModule(ServiceProvider, Id.Brain.Value))
        {
            return await (HookOwners.Neuron<ILinearInbound>(ServiceProvider, id) ?? Get<ILinearInbound>(id)).RebindMcp().ConfigureAwait(true);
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
        if (Snapshot.Status != ConnectionStatus.Connected) { return WebhookOutcome.Unknown; }
        if (await VerifyHookAsync(WebhookScheme.Linear, delivery.Hook, delivery.Signature, delivery.Body).ConfigureAwait(true) is { } failed) { return failed; }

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
            return await AcceptLinearEvent(receipt, cancellationToken).ConfigureAwait(true) ? WebhookOutcome.Accepted : WebhookOutcome.Duplicate;
        }
        catch (UnauthorizedAccessException) { return WebhookOutcome.Refused; }
    }

    internal async Task<bool> AcceptLinearEvent(LinearWebhookEvent receipt, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.Delivery);
        if (Snapshot.Status != ConnectionStatus.Connected) { return false; }
        if (!string.Equals(receipt.OrganizationId, Snapshot.OrganizationId, StringComparison.Ordinal))
        { throw new UnauthorizedAccessException($"The delivery does not address connection linear/{Key.Connection}."); }
        if (Processed(receipt.Delivery)) { return false; }

        var deliveries = ProcessedWith(receipt.Delivery);
        var now = Context.Time.GetUtcNow();
        var known = Snapshot.KnownIssues;
        var existingRef = receipt.IssueId is { Length: > 0 } id ? known.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.Ordinal)) : null;

        var identifier = !string.IsNullOrWhiteSpace(receipt.Identifier)
            ? LinearKeys.NormalizeIssueKey(receipt.Identifier!)
            : existingRef?.Identifier;
        var teamKey = !string.IsNullOrWhiteSpace(receipt.Team)
            ? LinearKeys.NormalizeTeamKey(receipt.Team!)
            : existingRef?.TeamKey ?? LinearKeys.TeamKeyFromIdentifier(identifier);
        var projectSlug = !string.IsNullOrWhiteSpace(receipt.Project) ? receipt.Project : existingRef?.Project;

        if (receipt.Type == "Issue" && receipt.IssueId is { Length: > 0 } issueId)
        {
            if (receipt.Action == "remove")
            {
                known = [.. known.Where(r => !string.Equals(r.Id, issueId, StringComparison.Ordinal))];
            }
            else if (identifier is { Length: > 0 })
            {
                var updatedRef = new LinearIssueRef(issueId, identifier, teamKey, projectSlug, receipt.UpdatedAt ?? now);
                known = [.. known.Where(r => !string.Equals(r.Id, issueId, StringComparison.Ordinal)).Append(updatedRef)];
            }
        }

        await SaveQuietly(Snapshot with { KnownIssues = known, ProcessedDeliveries = deliveries, LastWebhookAt = now }).ConfigureAwait(true);

        var issueKey = identifier ?? receipt.IssueId;
        if (issueKey is { Length: > 0 })
        {
            var enriched = identifier is { Length: > 0 } && string.IsNullOrWhiteSpace(receipt.Identifier)
                ? receipt with { Identifier = identifier, Team = receipt.Team ?? teamKey, Project = receipt.Project ?? projectSlug }
                : receipt;

            await Brain.Get<ILinearIssueSync>(LinearKeys.IssueId(Id.Brain, issueKey))
                .ApplyWebhookEvent(enriched, Snapshot.OrganizationId, ct)
                .ConfigureAwait(true);

            var issueTwinState = await Brain.Get<ILinearIssue>(LinearKeys.IssueId(Id.Brain, issueKey)).State(ct).ConfigureAwait(true);
            if (receipt.Type == "Issue" && receipt.Action == "remove")
            {
                await Brain.Get<ILinearTeamSync>(LinearKeys.TeamId(Id.Brain, teamKey))
                    .RemoveIssueSummary(receipt.IssueId ?? issueKey, identifier, webhookAt: now, ct: ct)
                    .ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(projectSlug))
                {
                    await Brain.Get<ILinearProjectSync>(LinearKeys.ProjectId(Id.Brain, projectSlug))
                        .RemoveIssue(receipt.IssueId ?? issueKey, identifier, ct)
                        .ConfigureAwait(true);
                }
            }
            else if (receipt.Type == "Issue")
            {
                var summary = issueTwinState.ToSummary();
                await Brain.Get<ILinearTeamSync>(LinearKeys.TeamId(Id.Brain, teamKey))
                    .RecordIssueSummary(summary, Snapshot.OrganizationId, Snapshot.OrganizationName, webhookAt: now, ct: ct)
                    .ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(summary.Project))
                {
                    await Brain.Get<ILinearProjectSync>(LinearKeys.ProjectId(Id.Brain, summary.Project!))
                        .UpsertIssue(summary, ct)
                        .ConfigureAwait(true);
                }
            }
            else
            {
                await Brain.Get<ILinearTeamSync>(LinearKeys.TeamId(Id.Brain, teamKey))
                    .RecordSyncMetadata(Snapshot.OrganizationId, Snapshot.OrganizationName, webhookAt: now, ct: ct)
                    .ConfigureAwait(true);
            }
        }

        return true;
    }

    public Task<LinearConnectionView> ReadConnection(CancellationToken cancellationToken = default)
    {
        RequireOwnBrain();
        return Task.FromResult(View());
    }

    public async Task<LinearConnectionView> Sync(CancellationToken cancellationToken = default)
    {
        RequireOwnBrain();
        if (Snapshot.Status != ConnectionStatus.Connected) { throw new InvalidOperationException("Connect Linear before syncing it."); }
        await CatchUpAsync(cancellationToken).ConfigureAwait(true);
        return View();
    }

    public Task<LinearIssueState?> CreateIssue(
        string teamKey,
        string title,
        string description,
        string? project,
        string? milestone,
        string? parentId,
        int priority,
        string[]? labels,
        CancellationToken ct = default)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected
            ? UseCredentialAsync((credential, token) => _api.CreateIssueAsync(credential.Value, teamKey, title, description, project, milestone, parentId, priority, labels, token), ct)
            : Task.FromResult<LinearIssueState?>(null);
    }

    public Task<LinearIssueState?> TransitionIssue(string issueKey, string statusName, CancellationToken ct = default)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected
            ? UseCredentialAsync((credential, token) => _api.UpdateIssueStateAsync(credential.Value, issueKey, statusName, token), ct)
            : Task.FromResult<LinearIssueState?>(null);
    }

    public Task<LinearIssueState?> UpdateIssueSpec(string issueKey, string? title, string? description, string[]? addBlockedBy, CancellationToken ct = default)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected
            ? UseCredentialAsync((credential, token) => _api.UpdateIssueSpecAsync(credential.Value, issueKey, title, description, addBlockedBy, token), ct)
            : Task.FromResult<LinearIssueState?>(null);
    }

    public Task<LinearIssueState?> AssignIssue(string issueKey, string? userOrAgent, CancellationToken ct = default)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected
            ? UseCredentialAsync((credential, token) => _api.AssignIssueAsync(credential.Value, issueKey, userOrAgent, token), ct)
            : Task.FromResult<LinearIssueState?>(null);
    }

    public Task<LinearCommentEntry?> CreateComment(string issueKey, string markdown, CancellationToken ct = default)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected
            ? UseCredentialAsync((credential, token) => _api.CreateCommentAsync(credential.Value, issueKey, markdown, token), ct)
            : Task.FromResult<LinearCommentEntry?>(null);
    }

    public Task<LinearMilestoneSummary?> EnsureMilestone(string projectSlug, string name, string description, CancellationToken ct = default)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected
            ? UseCredentialAsync((credential, token) => _api.EnsureProjectMilestoneAsync(credential.Value, projectSlug, name, description, token), ct)
            : Task.FromResult<LinearMilestoneSummary?>(null);
    }

    public Task<LinearIssueState?> ReadIssue(string issueKey, CancellationToken ct = default)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected
            ? UseCredentialAsync((credential, token) => _api.ReadIssueAsync(credential.Value, issueKey, token), ct)
            : Task.FromResult<LinearIssueState?>(null);
    }

    public Task<LinearProjectState?> ReadProject(string projectSlug, CancellationToken ct = default)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected
            ? UseCredentialAsync((credential, token) => _api.ReadProjectAsync(credential.Value, projectSlug, token), ct)
            : Task.FromResult<LinearProjectState?>(null);
    }

    public Task<LinearTeamState?> ReadTeam(string teamKey, CancellationToken ct = default)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected
            ? UseCredentialAsync((credential, token) => _api.ReadTeamAsync(credential.Value, teamKey, token), ct)
            : Task.FromResult<LinearTeamState?>(null);
    }

    // One-shot since-query (Linear has no redelivery): what changed since the last delivery or catch-up, synced to the 1:1 twins.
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

        var known = Snapshot.KnownIssues;
        var touchedTeams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var issue in issues.OrderBy(static issue => issue.UpdatedAt))
        {
            var previous = known.FirstOrDefault(r => string.Equals(r.Id, issue.Id, StringComparison.Ordinal));
            if (previous is not null && previous.UpdatedAt >= issue.UpdatedAt) { continue; }

            var identifier = !string.IsNullOrWhiteSpace(issue.Identifier) ? LinearKeys.NormalizeIssueKey(issue.Identifier) : issue.Id;
            var teamKey = !string.IsNullOrWhiteSpace(issue.Team)
                ? LinearKeys.NormalizeTeamKey(issue.Team!)
                : LinearKeys.TeamKeyFromIdentifier(identifier);

            var normalizedIssue = issue with { Identifier = identifier, Team = teamKey };
            var isNew = previous is null && normalizedIssue.CreatedAt is { } created && created > issuesSince;

            known = [.. known.Where(r => !string.Equals(r.Id, normalizedIssue.Id, StringComparison.Ordinal))
                .Append(new LinearIssueRef(normalizedIssue.Id, identifier, teamKey, normalizedIssue.Project, normalizedIssue.UpdatedAt))];
            touchedTeams.Add(teamKey);

            await Brain.Get<ILinearIssueSync>(LinearKeys.IssueId(Id.Brain, identifier))
                .ApplySyncedIssue(normalizedIssue, Snapshot.OrganizationId, isNew, emitSignal: !seeding, cancellationToken)
                .ConfigureAwait(true);

            var summary = normalizedIssue.ToSummary();
            await Brain.Get<ILinearTeamSync>(LinearKeys.TeamId(Id.Brain, teamKey))
                .RecordIssueSummary(summary, Snapshot.OrganizationId, Snapshot.OrganizationName, syncedAt: issues.Max(static i => i.UpdatedAt), ct: cancellationToken)
                .ConfigureAwait(true);

            if (!string.IsNullOrWhiteSpace(summary.Project))
            {
                await Brain.Get<ILinearProjectSync>(LinearKeys.ProjectId(Id.Brain, summary.Project!))
                    .UpsertIssue(summary, cancellationToken)
                    .ConfigureAwait(true);
            }
        }

        if (!seeding)
        {
            foreach (var comment in comments.OrderBy(static c => c.CreatedAt))
            {
                var knownRef = known.FirstOrDefault(r => string.Equals(r.Id, comment.IssueId, StringComparison.Ordinal));
                var issueKey = !string.IsNullOrWhiteSpace(comment.Identifier)
                    ? LinearKeys.NormalizeIssueKey(comment.Identifier)
                    : knownRef?.Identifier ?? comment.IssueId;

                var entry = new LinearCommentEntry
                {
                    Id = comment.Id,
                    Author = comment.Author,
                    Body = comment.Body,
                    Url = comment.Url,
                    CreatedAt = comment.CreatedAt,
                };
                await Brain.Get<ILinearIssueSync>(LinearKeys.IssueId(Id.Brain, issueKey))
                    .ApplySyncedComment(entry, Snapshot.OrganizationId, emitSignal: true, cancellationToken)
                    .ConfigureAwait(true);
            }
        }

        var issuesCursor = issues.Length == 0 ? (seeding ? now : issuesSince) : issues.Max(static issue => issue.UpdatedAt);
        var commentsCursor = comments.Length == 0 ? commentsSince : comments.Max(static comment => comment.CreatedAt);
        await SaveQuietly(Snapshot with { KnownIssues = known, IssuesSyncedAt = issuesCursor, CommentsSyncedAt = commentsCursor }).ConfigureAwait(true);

        if (touchedTeams.Count == 0)
        {
            foreach (var knownTeam in known.Select(static r => r.TeamKey).Where(static k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                await Brain.Get<ILinearTeamSync>(LinearKeys.TeamId(Id.Brain, knownTeam))
                    .RecordSyncMetadata(Snapshot.OrganizationId, Snapshot.OrganizationName, syncedAt: issuesCursor, ct: cancellationToken)
                    .ConfigureAwait(true);
            }
        }
    }

    private LinearWorkspaceState WithIdentity(LinearIdentity identity)
    {
        var changed = !string.Equals(identity.OrganizationId, Snapshot.OrganizationId, StringComparison.Ordinal);
        var basis = changed ? Snapshot with { KnownIssues = [], ProcessedDeliveries = [], IssuesSyncedAt = null, CommentsSyncedAt = null, LastWebhookAt = null } : Snapshot;
        return basis with
        {
            OrganizationId = identity.OrganizationId,
            OrganizationName = identity.OrganizationName,
            UrlKey = identity.UrlKey,
            ViewerName = identity.ViewerName,
            Account = identity.OrganizationName,
        };
    }

    private LinearConnectionView View() => new(
        Key.Connection,
        Snapshot.Status == ConnectionStatus.Connected,
        Snapshot.OrganizationId.Length > 0 ? Snapshot.OrganizationId : null,
        Snapshot.OrganizationName.Length > 0 ? Snapshot.OrganizationName : null,
        Snapshot.UrlKey.Length > 0 ? Snapshot.UrlKey : null,
        Snapshot.ViewerName.Length > 0 ? Snapshot.ViewerName : null,
        Snapshot.KnownIssues.Length,
        Snapshot.IssuesSyncedAt,
        Snapshot.LastWebhookAt,
        Snapshot.PendingRevokes.Any(static p => !p.Stopped && !p.NoClient),
        [.. Snapshot.PendingRevokes.Where(static p => p.Stopped || p.NoClient).Select(static p => p.Workspace).Distinct(StringComparer.Ordinal)],
        [.. Snapshot.KnownIssues.Select(static r => r.TeamKey).Where(static k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)]);

    private void RequireOwnBrain()
    {
        if (Context.Caller is not { } caller || (caller.Actor is not Actor.Kernel && caller.Brain.Value != Key.Brain))
        { throw new UnauthorizedAccessException($"Only the owning brain reaches connection linear/{Key.Connection}."); }
    }
}
