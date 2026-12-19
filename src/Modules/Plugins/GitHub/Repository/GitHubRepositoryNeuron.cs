using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Limits;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Hooks;
using IntoChat.OS.Modules.Integrations;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

[Neuron("github", State = "github")]
internal sealed partial class GitHubRepositoryNeuron : HookedConnectionNeuron<GitHubRepositoryState>, IGitHubInbound, IGitHubConnectionHost
{
    internal const string ValueSecretName = "value";
    internal const string GitHubMcpUrl = "https://api.githubcopilot.com/mcp/";
    internal const string GitHubMcpTitle = "GitHub MCP";
    internal const string GitHubMcpConnectionKey = "connection/mcp/github";
    internal static readonly RemoteMcpBinding McpBinding = new(GitHubModule.ManifestName, GitHubMcpConnectionKey, GitHubMcpUrl, GitHubMcpTitle, GitHubAuthBinder.IsGitHubUserOrPatToken);

    private readonly IGitHubRepositorySource _source;
    private readonly IGitHubUserAccess _access;
    private readonly IGitHubInstallationVerifier _verifier;
    private readonly GitHubAppRegistration _registration;
    private readonly GitHubTokenRefresher? _refresher;
    private readonly IIntegrationCloudBroker? _broker;
    private readonly GitHubWebhookProcessor _webhooks;
    private readonly GitHubHookLifecycle _hookLifecycle;

    public GitHubRepositoryNeuron(
        IGitHubRepositorySource source,
        IGitHubUserAccess access,
        IGitHubInstallationVerifier verifier,
        GitHubAppRegistration registration,
        GitHubTokenRefresher? refresher = null,
        IGitHubHookApi? hooks = null,
        IIntegrationCloudBroker? broker = null,
        ILogger<GitHubRepositoryNeuron>? logger = null)
        : base((ILogger?)logger ?? NullLogger<GitHubRepositoryNeuron>.Instance)
    {
        _source = source;
        _access = access;
        _verifier = verifier;
        _registration = registration;
        _refresher = refresher;
        _broker = broker;
        _webhooks = new GitHubWebhookProcessor(this, source);
        _hookLifecycle = new GitHubHookLifecycle(this, access, hooks, broker, _webhooks);
    }

    private string NormalizedAuthKind => GitHubAuthBinder.NormalizeAuthKind(Snapshot.AuthKind);
    public bool IsPatAuth => NormalizedAuthKind == "pat";
    public bool IsDirectAuth => NormalizedAuthKind is "pat" or "user-oauth";
    internal IGitHubConnectionHost Host => this;
    internal string HookSecretKey => HookSecretName;
    internal Task<SealedSecret> SealValueSecretAsync(string token) => SealSecretAsync(ValueSecretName, token);
    internal Task RefreshRepoHookAsync(bool force) => RefreshHookAsync(force);
    public GitHubRepository Repository => new(FullKey, Snapshot.AppId, Snapshot.InstallationId, Snapshot.RepositoryId, Snapshot.Owner, Snapshot.Name, NormalizedAuthKind);
    public string RepositoryFact => $"{Snapshot.Owner}/{Snapshot.Name}";
    private IPolicies Policies => Brain.Get<IPolicies>("default");
    GitHubRepositoryState IGitHubConnectionHost.Snapshot => Snapshot;
    string IGitHubConnectionHost.FullKey => FullKey;
    (string Brain, string Connector, string Connection) IGitHubConnectionHost.Key => Key;
    NeuronId IGitHubConnectionHost.Id => Id;
    IBrain IGitHubConnectionHost.Brain => Brain;
    IServiceProvider? IGitHubConnectionHost.ServiceProvider => ServiceProvider;
    ILogger IGitHubConnectionHost.Logger => Logger;
    TimeProvider IGitHubConnectionHost.Time => Context.Time;
    bool IGitHubConnectionHost.IsDeliveryProcessed(string deliveryId) => Processed(deliveryId);
    string[] IGitHubConnectionHost.AddProcessedDelivery(string deliveryId) => ProcessedWith(deliveryId);
    Task IGitHubConnectionHost.SaveQuietlyAsync(GitHubRepositoryState next) => SaveQuietly(next);
    Task IGitHubConnectionHost.MarkFailingAsync(string reason) => MarkFailing(reason);
    Task IGitHubConnectionHost.RevokeConnectionAsync(string reason) => RevokeAsync(reason);
    Task<WebhookOutcome?> IGitHubConnectionHost.VerifyIncomingHookAsync(string hook, string? signature, byte[] body) => VerifyHookAsync(WebhookScheme.GitHub, hook, signature, body);
    Task<T> IGitHubConnectionHost.UseConnectionCredentialAsync<T>(Func<Credential, CancellationToken, Task<T>> action, CancellationToken ct) => UseCredentialAsync(action, ct);
    Task<string> IGitHubConnectionHost.OpenConnectionHookSecretAsync() => OpenHookSecretAsync();
    Task IGitHubConnectionHost.ForgetConnectionHookAsync() => ForgetHookAsync();
    Task IGitHubConnectionHost.RebindSiblingAsync(NeuronId sibling) => RefreshSiblingAsync(sibling);

    protected override Task<OAuthGrant> AcceptGrantAsync(OAuthGrant grant)
        => GitHubGrantFlow.AcceptGrantAsync(this, _access, _verifier, _registration, grant);

    protected override Task OnConnectedAsync()
        => GitHubGrantFlow.OnConnectedAsync(this, _access, _verifier);

    protected override Task OnCredentialRotatedAsync()
        => IsDirectAuth ? McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Brain.Get<IConnection>, Logger) : Task.CompletedTask;

    protected override Task OnDisconnectedAsync()
        => GitHubGrantFlow.OnDisconnectedAsync(this, _verifier, _hookLifecycle, RebindAsync);

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        try
        {
            using var scope = IsDirectAuth ? GitHubCredentialScope.UsePersonalAccessToken(FullKey, credential.Value) : null;
            await _verifier.VerifyAsync(Repository, ct);
            return ConnectionProbeResult.Connected();
        }
        catch (GitHubAccessDeniedException error) { return ConnectionProbeResult.Failing(error.Message); }
    }

    protected override Task<OAuthGrant> RefreshAsync(Credential credential, CancellationToken ct)
        => credential.Refresh is { } refresh && IsDirectAuth && !IsPatAuth
            ? (_refresher ?? throw new InvalidOperationException("No GitHub token refresher is registered.")).RefreshAsync(Key.Brain, Snapshot.AuthMethodId, refresh, ct)
            : throw new InvalidOperationException("Only a GitHub user token refreshes.");

    public async Task Revoke(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Context.Caller?.Actor is not (Actor.Kernel or Actor.Module { Id: GitHubModule.ManifestName }))
        {
            throw new UnauthorizedAccessException($"Only the platform can revoke connection github/{Key.Connection}.");
        }
        await RevokeAsync(reason);
    }

    public Task<GitHubRepository?> Coordinates()
    {
        RequireOwnBrain();
        return Task.FromResult(Snapshot.Status == ConnectionStatus.Connected ? Repository : null);
    }

    public Task<bool> AcceptRepositoryEvent(RepositoryEvent receipt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.DeliveryId);
        RequireOwnBrain();
        RequireModule("delivers a GitHub event to");
        return _webhooks.AcceptRepositoryEventAsync(receipt, cancellationToken);
    }

    public Task<WebhookOutcome> AcceptHook(GitHubHookDelivery delivery, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        RequireOwnBrain();
        RequireModule("delivers a webhook to");
        return _webhooks.AcceptHookAsync(delivery, cancellationToken);
    }

    public Task RefreshHook(bool force) { RequireModule("refreshes the hook of"); return RefreshHookAsync(force); }

    public Task<bool> RebindMcp()
    {
        RequireModule("rebinds the GitHub MCP tools to");
        return Snapshot.Status == ConnectionStatus.Connected && IsDirectAuth
            ? McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Brain.Get<IConnection>, Logger)
            : Task.FromResult(false);
    }

    private async Task<bool> RebindAsync(string connectionId)
    {
        var id = new NeuronId(Id.Brain, GitHubModule.ManifestName, $"connection/{GitHubModule.ManifestName}/{connectionId}");
        using (Owners.AsModule(ServiceProvider, Id.Brain.Value))
        {
            return await (HookOwners.Neuron<IGitHubInbound>(ServiceProvider, id) ?? Brain.Get<IGitHubInbound>(id)).RebindMcp().ConfigureAwait(true);
        }
    }

    public Task<GitHubTwinResult> Query(GitHubTwinOp op, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(op);
        if (op.Kind == GitHubTwinOpKind.GetPullRequestDiff) { ArgumentNullException.ThrowIfNull(op.PrState); }
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, token) => GitHubGrantFlow.ExecuteQueryAsync(_source, repo, op, token), ct);
    }

    public Task<GitHubTwinResult> Mutate(GitHubTwinOp op, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(op);
        var plan = GitHubRepositoryMutationPlanner.Plan(_source, RepositoryFact, op);
        RequireOwnBrain();
        RequireAvailable();
        Task<GitHubTwinResult> Guarded(GitHubRepository repo, CancellationToken outerCt) => Policies.Guard(plan.Action, 1m, plan.Facts, token => plan.Work(repo, token), outerCt);
        return plan.IssueWrite ? ExecuteIssueWriteAsync(Guarded, ct) : ExecuteWithAuthAsync(Guarded, ct);
    }

    public Task<T> ExecuteWithAuthAsync<T>(Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        var repository = Repository;
        return !repository.IsDirectToken ? action(repository, ct) : UseCredentialAsync(async (credential, token) =>
        {
            using var scope = GitHubCredentialScope.UsePersonalAccessToken(repository.Key, credential.Value);
            return await action(repository, token).ConfigureAwait(true);
        }, ct);
    }

    private Task<T> ExecuteIssueWriteAsync<T>(Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct)
        => _broker is { } broker && IsDirectAuth && !IsPatAuth && Snapshot.BrokerInstallationId is > 0 && Snapshot.RepositoryId > 0
            ? GitHubGrantFlow.ExecuteAsBotAsync(this, broker, Snapshot.BrokerInstallationId.Value, action, ct)
            : ExecuteWithAuthAsync(action, ct);

    protected override HookOwners Owners => GitHubHookKeys.Owners;
    protected override HookFields Hook => new(Snapshot.HookId, Snapshot.HookUrl, Snapshot.ProcessedDeliveries);
    protected override bool CanHook => Snapshot.Status == ConnectionStatus.Connected && Snapshot.RepositoryId > 0;
    protected override bool OwnsHook => IsDirectAuth;
    protected override GitHubRepositoryState WithNewHook(IReadOnlyDictionary<string, SealedSecret> secrets, string hook) => Snapshot with { Secrets = secrets, HookId = hook, HookUrl = null };
    protected override Task RegisterHookAsync(Uri url) => _hookLifecycle.RegisterHookAsync(url);
    protected override Task CatchUpAsync() => _hookLifecycle.CatchUpAsync();
    internal Task ReconcileOnceAsync(CancellationToken cancellationToken) => _webhooks.ReconcileOnceAsync(cancellationToken);
    internal static (string Token, string? Target) ParseDirectConnectPayload(string rawValue) => GitHubAuthBinder.ParseDirectConnectPayload(rawValue);
    private Task RevokeAsync(string reason) { _verifier.Forget(FullKey); return MarkFailing(reason); }

    private async Task RefreshSiblingAsync(NeuronId sibling)
    {
        using (Owners.AsModule(ServiceProvider, Key.Brain))
        {
            await (HookOwners.Neuron<IGitHubInbound>(ServiceProvider, sibling) ?? Brain.Get<IGitHubInbound>(sibling)).RefreshHook(force: true).ConfigureAwait(true);
        }
    }

    private void RequireModule(string act)
    {
        if (Context.Caller?.Actor is not (Actor.Kernel or Actor.Module { Id: GitHubModule.ManifestName }))
        {
            throw new UnauthorizedAccessException($"Only the platform {act} connection github/{Key.Connection}.");
        }
    }

    private void RequireAvailable() { if (Snapshot.Status != ConnectionStatus.Connected) { throw new GitHubAccessDeniedException("Reconnect repository access before reading evidence."); } }

    private void RequireOwnBrain()
    {
        if (Context.Caller is not { } caller || (caller.Actor is not Actor.Kernel && caller.Brain.Value != Key.Brain))
        {
            throw new UnauthorizedAccessException($"Only the owning brain can deliver to connection github/{Key.Connection}.");
        }
    }
}
