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
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Linear;

[GenerateSerializer, Alias("linear.hook-delivery")]
internal sealed record LinearHookDelivery([property: Id(0)] string Hook, [property: Id(1)] string DeliveryId, [property: Id(2)] byte[] Body, [property: Id(3)] string? Signature);

[NeuronAlias("linear.inbound"), DefaultNeuronType(LinearModule.ManifestName)]
internal interface ILinearInbound
{
    Task<WebhookOutcome> AcceptHook(LinearHookDelivery delivery, CancellationToken cancellationToken = default);
    Task RefreshHook(bool force);
    Task<bool> RebindMcp();
    Task RetryRevoke();
    Task<string?> BeginSignIn(CancellationToken cancellationToken = default);
    Task<LinearConnectionView> Sync(CancellationToken cancellationToken = default);
    [ReadOnlyCall] Task<LinearConnectionView> ReadConnection(CancellationToken cancellationToken = default);
    [ReadOnlyCall] Task<LinearTwinResult> Query(LinearTwinOp op, CancellationToken ct = default);
    Task<LinearTwinResult> Mutate(LinearTwinOp op, CancellationToken ct = default);
}

internal enum LinearTwinOpKind { ReadIssue, ReadProject, ReadTeam, CreateIssue, TransitionIssue, UpdateIssueSpec, AssignIssue, CreateComment, EnsureMilestone }

[GenerateSerializer, Alias("linear.twin-op")]
internal sealed record LinearTwinOp(
    [property: Id(0)] LinearTwinOpKind Kind, [property: Id(1)] string Key = "", [property: Id(2)] string? TextA = null,
    [property: Id(3)] string? TextB = null, [property: Id(4)] string? TextC = null, [property: Id(5)] string? TextD = null,
    [property: Id(6)] string? TextE = null, [property: Id(7)] int Priority = 0, [property: Id(8)] string[]? Items = null);

[GenerateSerializer, Alias("linear.twin-result")]
internal sealed record LinearTwinResult(
    [property: Id(0)] LinearIssueState? Issue = null, [property: Id(1)] LinearProjectState? Project = null,
    [property: Id(2)] LinearTeamState? Team = null, [property: Id(3)] LinearCommentEntry? Comment = null, [property: Id(4)] LinearMilestoneSummary? Milestone = null);

[Neuron(LinearModule.ManifestName, State = "linear")]
internal sealed partial class LinearWorkspaceNeuron(LinearApi api, ILogger<LinearWorkspaceNeuron>? logger = null)
    : HookedConnectionNeuron<LinearWorkspaceState>((ILogger?)logger ?? NullLogger<LinearWorkspaceNeuron>.Instance), ILinearInbound
{
    internal const string SignInTimerName = "linear.sign-in";
    internal const string VerifierSecretName = "oauth-verifier";
    internal static readonly TimeSpan SeedWindow = TimeSpan.FromDays(7);
    internal static readonly TimeSpan SignInCheck = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan LongestSignIn = TimeSpan.FromMinutes(10);
    internal const string RevokeReminderName = "linear.revoke";

    private bool _brokeredSignIn;

    internal LinearOptions Options => (ServiceProvider?.GetService(typeof(IOptions<LinearOptions>)) as IOptions<LinearOptions>)?.Value ?? new LinearOptions();
    internal RemoteMcpBinding McpBinding => new(LinearModule.ManifestName, "connection/mcp/linear", Options.McpUrl, "Linear MCP", RemoteMcpBinding.AnyToken);
    internal IIntegrationCloudBroker? Broker => ServiceProvider?.GetService(typeof(IIntegrationCloudBroker)) as IIntegrationCloudBroker;
    internal LinearApi Api => api;
    internal IBrain NeuronBrain => Brain;
    internal IServiceProvider? Services => ServiceProvider;
    internal (string Brain, string Connector, string Connection) KeyRef => Key;
    internal string KeyFull => FullKey;
    internal ILogger LoggerRef => Logger;
    internal LinearWorkspaceState CurrentSnapshot => Snapshot;
    internal NeuronId NeuronId => Id;
    internal static string AccessSecret => AccessSecretName;
    internal static string RefreshSecret => RefreshSecretName;

    internal static TimeSpan RevokeRetryAfter(int attempts) => TimeSpan.FromMinutes(Math.Min(360, Math.Pow(5, Math.Min(attempts, 6)) / 5));

    protected override HookOwners Owners => LinearHookKeys.Owners;
    protected override HookFields Hook => new(Snapshot.HookId, Snapshot.HookUrl, Snapshot.ProcessedDeliveries);
    protected override bool CanHook => Snapshot.Status == ConnectionStatus.Connected && Snapshot.OrganizationId.Length > 0;

    protected override LinearWorkspaceState WithNewHook(IReadOnlyDictionary<string, SealedSecret> secrets, string hook)
        => Snapshot with { Secrets = secrets, HookId = hook, HookUrl = null };

    protected override Task CatchUpAsync() => CatchUpAsync(CancellationToken.None);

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
        if (string.Equals(name, SignInTimerName, StringComparison.Ordinal)) { await LinearAuthFlow.TryCompleteSignInAsync(this, cancellationToken).ConfigureAwait(true); return; }
        if (string.Equals(name, RevokeReminderName, StringComparison.Ordinal)) { await LinearRevokeCoordinator.RetryAsync(this).ConfigureAwait(true); return; }
        await base.OnReminder(name, cancellationToken).ConfigureAwait(true);
    }

    protected override async Task<OAuthGrant> AcceptGrantAsync(OAuthGrant grant)
    {
        var identity = await api.ReadIdentityAsync(grant.AccessToken, CancellationToken.None).ConfigureAwait(true);
        await SaveQuietly(LinearAuthFlow.WithIdentity(Snapshot, identity) with { BrokeredGrant = _brokeredSignIn }).ConfigureAwait(true);
        return grant;
    }

    protected override async Task OnConnectedAsync()
    {
        if (string.IsNullOrWhiteSpace(Snapshot.OrganizationId) && !await LinearAuthFlow.TryReadInitialIdentityAsync(this).ConfigureAwait(true)) { return; }
        await McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Get<IConnection>, Logger).ConfigureAwait(true);
        await RefreshHookAsync(force: true).ConfigureAwait(true);
    }

    public Task RefreshHook(bool force) { RequireModule("refreshes the hook of"); return RefreshHookAsync(force); }

    public Task<bool> RebindMcp()
    {
        RequireModule("rebinds the Linear MCP tools to");
        return Snapshot.Status == ConnectionStatus.Connected ? McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Get<IConnection>, Logger) : Task.FromResult(false);
    }

    public Task RetryRevoke() { RequireModule("revokes the grant of"); return LinearRevokeCoordinator.RetryAsync(this); }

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
            Snapshot.WebhookId is { } existing && await api.UpdateWebhookAsync(credential.Value, existing, url, secret, ct).ConfigureAwait(true)
                ? existing : await api.CreateWebhookAsync(credential.Value, url, secret, ct).ConfigureAwait(true),
            CancellationToken.None).ConfigureAwait(true);
        if (webhookId is null) { WarnWebhookRefused(Logger, FullKey); }
        await SaveQuietly(Snapshot with { WebhookId = webhookId, HookUrl = webhookId is null ? null : url.AbsoluteUri }).ConfigureAwait(true);
    }

    public Task<string?> BeginSignIn(CancellationToken cancellationToken = default)
    {
        RequireOwnBrain();
        return LinearAuthFlow.BeginSignInAsync(this, cancellationToken);
    }

    internal async Task AcceptBrokerGrantAsync(OAuthGrant grant)
    {
        _brokeredSignIn = true;
        try { await AcceptGrant(grant).ConfigureAwait(true); }
        finally { _brokeredSignIn = false; }
    }

    protected override async Task<OAuthGrant> RefreshAsync(Credential credential, CancellationToken ct)
        => credential.Refresh is { } refresh && await Broker.TryRefreshBrokerGrantAsync(LinearModule.ManifestName, Snapshot.AuthMethodId, refresh, Context.Time, ct).ConfigureAwait(true) is { } grant
            ? grant : await base.RefreshAsync(credential, ct).ConfigureAwait(true);

    protected override Task OnCredentialRotatedAsync() => McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Get<IConnection>, Logger);

    protected override async Task OnDisconnectedAsync() => await LinearRevokeCoordinator.DisconnectAsync(this).ConfigureAwait(true);

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        try
        {
            var identity = await api.ReadIdentityAsync(credential.Value, ct).ConfigureAwait(true);
            return !string.IsNullOrWhiteSpace(Snapshot.OrganizationId) && identity.OrganizationId != Snapshot.OrganizationId
                ? ConnectionProbeResult.Failing("The credential now belongs to another Linear workspace. Connect Linear again.")
                : ConnectionProbeResult.Connected($"Connected to {identity.OrganizationName}.");
        }
        catch (LinearAccessDeniedException error) { return ConnectionProbeResult.Expired(error.Message); }
    }

    public Task<WebhookOutcome> AcceptHook(LinearHookDelivery delivery, CancellationToken cancellationToken = default)
        => LinearWebhookSync.AcceptHookAsync(this, delivery, cancellationToken);

    internal Task<bool> AcceptLinearEvent(LinearWebhookEvent receipt, CancellationToken ct = default)
        => LinearWebhookSync.AcceptLinearEventAsync(this, receipt, ct);

    public Task<LinearConnectionView> ReadConnection(CancellationToken cancellationToken = default) { RequireOwnBrain(); return Task.FromResult(View()); }

    public async Task<LinearConnectionView> Sync(CancellationToken cancellationToken = default)
    {
        RequireOwnBrain();
        if (Snapshot.Status != ConnectionStatus.Connected) { throw new InvalidOperationException("Connect Linear before syncing it."); }
        await CatchUpAsync(cancellationToken).ConfigureAwait(true);
        return View();
    }

    public Task<LinearTwinResult> Query(LinearTwinOp op, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(op);
        return WhenConnectedAsync(async (tokenValue, token) => op.Kind switch
        {
            LinearTwinOpKind.ReadIssue => new LinearTwinResult(Issue: await api.ReadIssueAsync(tokenValue, op.Key, token).ConfigureAwait(true)),
            LinearTwinOpKind.ReadProject => new LinearTwinResult(Project: await api.ReadProjectAsync(tokenValue, op.Key, token).ConfigureAwait(true)),
            LinearTwinOpKind.ReadTeam => new LinearTwinResult(Team: await api.ReadTeamAsync(tokenValue, op.Key, token).ConfigureAwait(true)),
            _ => throw new ArgumentOutOfRangeException(nameof(op), op.Kind, "Unsupported Linear query."),
        }, ct);
    }

    public Task<LinearTwinResult> Mutate(LinearTwinOp op, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(op);
        return WhenConnectedAsync(async (tokenValue, token) => op.Kind switch
        {
            LinearTwinOpKind.CreateIssue => new LinearTwinResult(Issue: await api.CreateIssueAsync(tokenValue, op.Key, op.TextA ?? "", op.TextB ?? "", op.TextC, op.TextD, op.TextE, op.Priority, op.Items, token).ConfigureAwait(true)),
            LinearTwinOpKind.TransitionIssue => new LinearTwinResult(Issue: await api.UpdateIssueStateAsync(tokenValue, op.Key, op.TextA ?? "", token).ConfigureAwait(true)),
            LinearTwinOpKind.UpdateIssueSpec => new LinearTwinResult(Issue: await api.UpdateIssueSpecAsync(tokenValue, op.Key, op.TextA, op.TextB, op.Items, token).ConfigureAwait(true)),
            LinearTwinOpKind.AssignIssue => new LinearTwinResult(Issue: await api.AssignIssueAsync(tokenValue, op.Key, op.TextA, token).ConfigureAwait(true)),
            LinearTwinOpKind.CreateComment => new LinearTwinResult(Comment: await api.CreateCommentAsync(tokenValue, op.Key, op.TextA ?? "", token).ConfigureAwait(true)),
            LinearTwinOpKind.EnsureMilestone => new LinearTwinResult(Milestone: await api.EnsureProjectMilestoneAsync(tokenValue, op.Key, op.TextA ?? "", op.TextB ?? "", token).ConfigureAwait(true)),
            _ => throw new ArgumentOutOfRangeException(nameof(op), op.Kind, "Unsupported Linear mutation."),
        }, ct);
    }

    internal Task CatchUpAsync(CancellationToken cancellationToken) => LinearWebhookSync.CatchUpAsync(this, cancellationToken);
    internal Task SaveStateQuietlyAsync(LinearWorkspaceState state) => SaveQuietly(state);
    internal Task<string> OpenSealedSecretAsync(SealedSecret secret) => OpenSecretAsync(secret);
    internal Task<T> RunWithCredentialAsync<T>(Func<Credential, CancellationToken, Task<T>> action, CancellationToken ct) => UseCredentialAsync(action, ct);
    internal Task<WebhookOutcome?> VerifyHookDeliveryAsync(WebhookScheme scheme, string hook, string? signature, byte[] body) => VerifyHookAsync(scheme, hook, signature, body);
    internal bool IsProcessed(string deliveryId) => Processed(deliveryId);
    internal string[] ProcessedDeliveriesWith(string deliveryId) => ProcessedWith(deliveryId);
    internal Task ForgetRegisteredHookAsync() => ForgetHookAsync();
    internal Task<bool> RebindConnectionAsync(string connectionId) => RebindAsync(connectionId);
    internal DateTimeOffset UtcNow() => Context.Time.GetUtcNow();
    internal void StopReminder(string name) => Context.Reminders.Stop(name);
    internal Task StartReminderAsync(string name, TimeSpan due, TimeSpan period) => Context.Reminders.Start(name, due, period);
    internal void RequireOwnBrain() { if (Context.Caller is not { } caller || (caller.Actor is not Actor.Kernel && caller.Brain.Value != Key.Brain)) { throw new UnauthorizedAccessException($"Only the owning brain reaches connection linear/{Key.Connection}."); } }
    internal void RequireModule(string act) { if (Context.Caller?.Actor is not (Actor.Kernel or Actor.Module { Id: LinearModule.ManifestName })) { throw new UnauthorizedAccessException($"Only the platform {act} connection linear/{Key.Connection}."); } }
    internal T GetSiblingNeuron<T>(NeuronId id) where T : class => Get<T>(id);
    internal Task<SealedSecret> SealConnectionSecretAsync(string name, string value) => SealSecretAsync(name, value);
    internal Task MarkConnectionFailingAsync(string reason) => MarkFailing(reason);
    internal IConnectionCatalog GetCatalog(NeuronId id) => Brain.Get<IConnectionCatalog>(id);

    private async Task<bool> RebindAsync(string connectionId)
    {
        var id = LinearKeys.ConnectionId(Id.Brain, connectionId);
        using (Owners.AsModule(ServiceProvider, Id.Brain.Value))
        {
            return await (HookOwners.Neuron<ILinearInbound>(ServiceProvider, id) ?? Get<ILinearInbound>(id)).RebindMcp().ConfigureAwait(true);
        }
    }

    private Task<LinearTwinResult> WhenConnectedAsync(Func<string, CancellationToken, Task<LinearTwinResult>> op, CancellationToken ct)
    {
        RequireOwnBrain();
        return Snapshot.Status == ConnectionStatus.Connected ? UseCredentialAsync((credential, token) => op(credential.Value, token), ct) : Task.FromResult(new LinearTwinResult());
    }

    private LinearConnectionView View() => new(
        Key.Connection, Snapshot.Status == ConnectionStatus.Connected,
        Snapshot.OrganizationId.Length > 0 ? Snapshot.OrganizationId : null,
        Snapshot.OrganizationName.Length > 0 ? Snapshot.OrganizationName : null,
        Snapshot.UrlKey.Length > 0 ? Snapshot.UrlKey : null,
        Snapshot.ViewerName.Length > 0 ? Snapshot.ViewerName : null,
        Snapshot.KnownIssues.Length, Snapshot.IssuesSyncedAt, Snapshot.LastWebhookAt,
        Snapshot.PendingRevokes.Any(static p => !p.Stopped && !p.NoClient),
        [.. Snapshot.PendingRevokes.Where(static p => p.Stopped || p.NoClient).Select(static p => p.Workspace).Distinct(StringComparer.Ordinal)],
        [.. Snapshot.KnownIssues.Select(static r => r.TeamKey).Where(static k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)]);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Linear refused a webhook for {ConnectionKey}: live updates need a workspace admin sign-in.")]
    private static partial void WarnWebhookRefused(ILogger logger, string connectionKey);
}
