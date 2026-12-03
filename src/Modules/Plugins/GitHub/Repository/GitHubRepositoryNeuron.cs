using System.Globalization;
using System.Text.Json;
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

namespace IntoChat.OS.Modules.Microsoft.GitHub;

// One repository connection, keyed {brain}/connection/github/{id}. Supports three auth modes:
// Fine-Grained PAT ("pat"), user OAuth token ("user-oauth" when no GitHub App is registered),
// and GitHub App installation tokens ("app").
[Neuron("github", State = "github")]
internal sealed class GitHubRepositoryNeuron : HookedConnectionNeuron<GitHubRepositoryState>, IGitHubInbound
{
    private const string ValueSecretName = "value";
    internal const string GitHubMcpUrl = "https://api.githubcopilot.com/mcp/";
    internal const string GitHubMcpTitle = "GitHub MCP";
    internal const string GitHubMcpConnectionKey = "connection/mcp/github";
    // The GitHub MCP server takes a user token or a PAT, never an installation token.
    private static readonly RemoteMcpBinding McpBinding = new(GitHubModule.ManifestName, GitHubMcpConnectionKey, GitHubMcpUrl, GitHubMcpTitle, IsGitHubUserOrPatToken);
    private const string RevokedDetail = "GitHub revoked access to the repository. Reconnect GitHub.";

    private readonly IGitHubRepositorySource _source;
    private readonly IGitHubUserAccess _access;
    private readonly IGitHubInstallationVerifier _verifier;
    private readonly GitHubAppRegistration _registration;

    public GitHubRepositoryNeuron(
        IGitHubRepositorySource source,
        IGitHubUserAccess access,
        IGitHubInstallationVerifier verifier,
        GitHubAppRegistration registration)
    {
        _source = source;
        _access = access;
        _verifier = verifier;
        _registration = registration;
    }

    private string NormalizedAuthKind => Snapshot.AuthKind?.ToLowerInvariant() switch
    {
        "pat" => "pat",
        "user-oauth" => "user-oauth",
        _ => "app",
    };

    private bool IsPatAuth => NormalizedAuthKind == "pat";
    private bool IsDirectAuth => NormalizedAuthKind is "pat" or "user-oauth";
    private GitHubRepository Repository => new(FullKey, Snapshot.AppId, Snapshot.InstallationId, Snapshot.RepositoryId, Snapshot.Owner, Snapshot.Name, NormalizedAuthKind);
    private IPolicies Policies => Brain.Get<IPolicies>("default");
    private string RepositoryFact => $"{Snapshot.Owner}/{Snapshot.Name}";

    private GitHubTokenRefresher Refresher => ServiceProvider?.GetService(typeof(GitHubTokenRefresher)) as GitHubTokenRefresher
        ?? throw new InvalidOperationException("No GitHub token refresher is registered.");

    private IIntegrationCloudBroker? Broker => ServiceProvider?.GetService(typeof(IIntegrationCloudBroker)) as IIntegrationCloudBroker;

    protected override async Task<OAuthGrant> AcceptGrantAsync(OAuthGrant grant)
    {
        if (IsPersonalAccessTokenGrant(grant))
        {
            await ApplyDirectAuthAsync("pat", grant.AccessToken, grant.Target, responseMetadata: grant.Response).ConfigureAwait(true);
            return grant with { RefreshToken = null, ExpiresAt = null };
        }

        var appId = IsUserOAuthGrant(grant)
            ? null
            : await _registration.ReadAppIdAsync(CancellationToken.None).ConfigureAwait(true);

        if (appId is null)
        {
            await ApplyDirectAuthAsync("user-oauth", grant.AccessToken, grant.Target, responseMetadata: grant.Response).ConfigureAwait(true);
            return grant;
        }

        var target = grant.Target ?? throw new GitHubUnavailableException("Choose one GitHub repository.");
        var resolved = (await _access.ResolveAsync(grant.AccessToken, appId.Value, target, CancellationToken.None).ConfigureAwait(true)) with { Key = FullKey, AuthKind = "app" };
        await _verifier.VerifyAsync(resolved, CancellationToken.None).ConfigureAwait(true);
        await GitHubRepositoryIndexCoordinator.RemoveStaleAsync(
            ServiceProvider,
            FullKey,
            Snapshot.InstallationId,
            Snapshot.RepositoryId,
            resolved.InstallationId,
            resolved.RepositoryId).ConfigureAwait(true);
        await SaveQuietly(BuildConnectedState(resolved, "app")).ConfigureAwait(true);
        return grant with { AccessToken = "installation", RefreshToken = null, ExpiresAt = null };
    }

    private async Task ApplyDirectAuthAsync(
        string authKind,
        string token,
        string? explicitTarget,
        string? responseMetadata = null,
        bool sealTokenAsValueSecret = false)
    {
        var effectiveTarget = explicitTarget
            ?? TryExtractTargetFromResponse(responseMetadata)
            ?? ExistingOrDerivedTarget()
            ?? throw new GitHubUnavailableException("Choose one GitHub repository.");

        var resolved = (await _access.ResolvePersonalAccessTokenAsync(token, effectiveTarget, CancellationToken.None).ConfigureAwait(true))
            with
        { Key = FullKey, AuthKind = authKind };
        using (GitHubCredentialScope.UsePersonalAccessToken(FullKey, token))
        {
            await _verifier.VerifyAsync(resolved, CancellationToken.None).ConfigureAwait(true);
        }

        await GitHubRepositoryIndexCoordinator.RemoveStaleAsync(
            ServiceProvider,
            FullKey,
            Snapshot.InstallationId,
            Snapshot.RepositoryId,
            nextInstallationId: 0,
            nextRepositoryId: resolved.RepositoryId).ConfigureAwait(true);

        Dictionary<string, SealedSecret>? updatedSecrets = null;
        if (sealTokenAsValueSecret)
        {
            updatedSecrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal)
            {
                [ValueSecretName] = await SealSecretAsync(ValueSecretName, token).ConfigureAwait(true),
            };
        }

        await SaveQuietly(BuildConnectedState(resolved, authKind, updatedSecrets)).ConfigureAwait(true);
    }

    private GitHubRepositoryState BuildConnectedState(
        GitHubRepository resolved,
        string authKind,
        Dictionary<string, SealedSecret>? updatedSecrets = null)
    {
        var isApp = string.Equals(authKind, "app", StringComparison.Ordinal);
        var baseState = Snapshot.RepositoryId != resolved.RepositoryId
            ? Snapshot with { PullRequests = [], Issues = [], LastWebhookAt = null }
            : Snapshot;
        var next = baseState with
        {
            AuthKind = authKind,
            AppId = isApp ? resolved.AppId : 0,
            InstallationId = isApp ? resolved.InstallationId : 0,
            RepositoryId = resolved.RepositoryId,
            Owner = resolved.Owner,
            Name = resolved.Name,
            Account = $"{resolved.Owner}/{resolved.Name}",
        };
        return updatedSecrets is not null ? next with { Secrets = updatedSecrets } : next;
    }

    protected override async Task OnConnectedAsync()
    {
        if (string.Equals(Snapshot.AuthMethodId, "pat", StringComparison.OrdinalIgnoreCase)
            && Snapshot.Secrets.ContainsKey(ValueSecretName))
        {
            await FinalizeDirectPatConnectAsync().ConfigureAwait(true);
        }

        await GitHubRepositoryIndexCoordinator.RegisterConnectedAsync(
            ServiceProvider,
            FullKey,
            Snapshot.InstallationId,
            Snapshot.RepositoryId,
            IsDirectAuth).ConfigureAwait(true);

        if (!string.IsNullOrWhiteSpace(Snapshot.Owner) && !string.IsNullOrWhiteSpace(Snapshot.Name))
        {
            await Brain.Get<IGitHubRepositoryIndex>(
                IGitHubRepositoryIndex.RepoOwnerRelativeKey(Snapshot.Owner, Snapshot.Name))
                .Add(FullKey)
                .ConfigureAwait(true);

            await Brain.Get<IGitHubRepoSync>(RepositoryFact).SyncMetadata(new GitHubRepoState
            {
                RepositoryId = Snapshot.RepositoryId,
                Owner = Snapshot.Owner,
                Name = Snapshot.Name,
                Connected = true,
                ConnectionKey = FullKey,
            }).ConfigureAwait(true);
        }

        if (IsDirectAuth)
        {
            await McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Brain.Get<IConnection>, GetLogger()).ConfigureAwait(true);
        }

        await RefreshHookAsync(force: true).ConfigureAwait(true);
    }

    protected override Task OnCredentialRotatedAsync()
        => IsDirectAuth
            ? McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Brain.Get<IConnection>, GetLogger())
            : Task.CompletedTask;

    protected override async Task OnDisconnectedAsync()
    {
        _verifier.Forget(FullKey);

        await GitHubRepositoryIndexCoordinator.UnregisterDisconnectedAsync(
            ServiceProvider,
            FullKey,
            Snapshot.InstallationId,
            Snapshot.RepositoryId).ConfigureAwait(true);

        if (!string.IsNullOrWhiteSpace(Snapshot.Owner) && !string.IsNullOrWhiteSpace(Snapshot.Name))
        {
            await Brain.Get<IGitHubRepositoryIndex>(
                IGitHubRepositoryIndex.RepoOwnerRelativeKey(Snapshot.Owner, Snapshot.Name))
                .Remove(FullKey)
                .ConfigureAwait(true);

            await Brain.Get<IGitHubRepoSync>(RepositoryFact).SyncMetadata(new GitHubRepoState
            {
                RepositoryId = Snapshot.RepositoryId,
                Owner = Snapshot.Owner,
                Name = Snapshot.Name,
                Connected = false,
                ConnectionKey = "",
            }).ConfigureAwait(true);
        }

        await McpBinding.ReleaseAsync(Id.Brain, Key.Connection, Brain.Get<IConnectionCatalog>,
            Brain.Get<IConnection>, RebindAsync, GetLogger()).ConfigureAwait(true);

        await RemoveHookAsync().ConfigureAwait(true);
    }

    protected override async Task<ConnectionProbeResult> ProbeAsync(Credential credential, CancellationToken ct)
    {
        try
        {
            using var scope = IsDirectAuth ? GitHubCredentialScope.UsePersonalAccessToken(FullKey, credential.Value) : null;
            await _verifier.VerifyAsync(Repository, ct);
            return ConnectionProbeResult.Connected();
        }
        catch (GitHubAccessDeniedException error)
        {
            return ConnectionProbeResult.Failing(error.Message);
        }
    }

    protected override Task<OAuthGrant> RefreshAsync(Credential credential, CancellationToken ct)
        => credential.Refresh is { } refresh && IsDirectAuth && !IsPatAuth
            ? Refresher.RefreshAsync(Key.Brain, Snapshot.AuthMethodId, refresh, ct)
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

    public async Task<bool> AcceptRepositoryEvent(RepositoryEvent receipt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.DeliveryId);
        RequireOwnBrain();
        RequireModule("delivers a GitHub event to");
        if (Snapshot.Status != ConnectionStatus.Connected) { return false; }
        if ((!IsDirectAuth && receipt.Installation != Snapshot.InstallationId)
            || receipt.Repository is { } repository && repository != Snapshot.RepositoryId
            || (IsDirectAuth && receipt.Repository is null && receipt.Event != "ping")
            || (!IsDirectAuth && receipt.App is { } app && app != Snapshot.AppId))
        {
            throw new UnauthorizedAccessException($"The delivery does not address connection github/{Key.Connection}.");
        }

        if (Processed(receipt.DeliveryId)) { return false; }

        var deliveries = ProcessedWith(receipt.DeliveryId);
        if (receipt.Action == "revoked")
        {
            await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = Context.Time.GetUtcNow() });
            await RevokeAsync(RevokedDetail);
            return true;
        }

        try
        {
            await ApplyAsync(receipt.Number, receipt, deliveries, Context.Time.GetUtcNow(), cancellationToken);
        }
        catch (GitHubAccessDeniedException error)
        {
            await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries });
            await MarkFailing(error.Message);
        }

        return true;
    }

    public async Task<WebhookOutcome> AcceptHook(GitHubHookDelivery delivery, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        RequireOwnBrain();
        RequireModule("delivers a webhook to");
        var lifecycle = delivery.Forwarded && delivery.Event == "installation";
        if (Snapshot.Status != ConnectionStatus.Connected && !lifecycle) { return WebhookOutcome.Unknown; }
        if (!delivery.Forwarded
            && await VerifyHookAsync(WebhookScheme.GitHub, delivery.Hook, delivery.Signature, delivery.Body).ConfigureAwait(true) is { } failed)
        {
            return failed;
        }

        if (Processed(delivery.DeliveryId)) { return WebhookOutcome.Duplicate; }
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(delivery.Body, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException)
        {
            return WebhookOutcome.BadRequest;
        }

        using (document)
        {
            var payload = document.RootElement;
            if (delivery.Forwarded && delivery.Event == "installation")
            {
                return await AcceptInstallationLifecycleAsync(delivery.DeliveryId, payload).ConfigureAwait(true);
            }

            if (GitHubHookReceiver.RejectCheckPayloadWithInvalidHeadSha(payload, delivery.Event)) { return WebhookOutcome.BadRequest; }
            var classification = GitHubWebhookHandler.Classify(Repository, payload, delivery.Event);
            if (classification.Failure is { } failure) { return failure; }
            var receipt = GitHubWebhookHandler.ToEvent(
                delivery.DeliveryId,
                classification,
                payload,
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(delivery.Body)),
                GitHubWebhookHandler.Number(payload, "installation", "id"),
                GitHubWebhookHandler.Number(payload, "repository", "id"),
                app: null);
            try
            {
                return await AcceptRepositoryEvent(receipt, cancellationToken).ConfigureAwait(true) ? WebhookOutcome.Accepted : WebhookOutcome.Duplicate;
            }
            catch (UnauthorizedAccessException)
            {
                return WebhookOutcome.Refused;
            }
        }
    }

    private async Task<WebhookOutcome> AcceptInstallationLifecycleAsync(string deliveryId, JsonElement payload)
    {
        if (Snapshot.BrokerInstallationId is not { } installation || GitHubWebhookHandler.Number(payload, "installation", "id") != installation)
        {
            return WebhookOutcome.Ignored;
        }

        var deliveries = ProcessedWith(deliveryId);
        switch (GitHubWebhookHandler.String(payload, "action"))
        {
            case "deleted" or "suspend":
                await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = Context.Time.GetUtcNow() }).ConfigureAwait(true);
                await RevokeAsync(RevokedDetail).ConfigureAwait(true);
                return WebhookOutcome.Accepted;
            case "unsuspend":
                await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries, LastWebhookAt = Context.Time.GetUtcNow() }).ConfigureAwait(true);
                return WebhookOutcome.Accepted;
            default:
                return WebhookOutcome.Ignored;
        }
    }

    public Task RefreshHook(bool force)
    {
        RequireModule("refreshes the hook of");
        return RefreshHookAsync(force);
    }

    public Task<bool> RebindMcp()
    {
        RequireModule("rebinds the GitHub MCP tools to");
        return Snapshot.Status == ConnectionStatus.Connected && IsDirectAuth
            ? McpBinding.BindAsync(Id.Brain, UseCredentialAsync, Brain.Get<IConnection>, GetLogger())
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

    private void RequireModule(string act)
    {
        if (Context.Caller?.Actor is not (Actor.Kernel or Actor.Module { Id: GitHubModule.ManifestName }))
        {
            throw new UnauthorizedAccessException($"Only the platform {act} connection github/{Key.Connection}.");
        }
    }

    // Authenticated twin execution faces:
    public Task<string> ExecuteGetDefaultBranch(CancellationToken ct = default)
    {
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync(_source.GetDefaultBranchAsync, ct);
    }

    public Task<GitHubIssueSummary[]> ExecuteListOpenIssues(string? label, string? assignee, CancellationToken ct = default)
    {
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, token) => _source.ListOpenIssuesAsync(repo, label, assignee, token), ct);
    }

    public Task<GitHubPrSummary[]> ExecuteListOpenPullRequests(string? baseBranch, CancellationToken ct = default)
    {
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, token) => _source.ListOpenPullRequestsAsync(repo, baseBranch, token), ct);
    }

    public Task<GitHubIssueState> ExecuteGetIssue(int number, CancellationToken ct = default)
    {
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, token) => _source.GetIssueAsync(repo, number, token), ct);
    }

    public Task<GitHubIssueState> ExecuteCreateIssue(string title, string body, string[]? labels, string[]? assignees, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        RequireOwnBrain();
        RequireAvailable();
        var facts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Repository"] = RepositoryFact,
            ["Title"] = title.Trim(),
        };

        return ExecuteIssueWriteAsync((repo, outerCt) =>
            Policies.Guard(
                "github.issue.create",
                1m,
                facts,
                token => _source.CreateIssueAsync(repo, title, body, labels, assignees, token),
                outerCt),
            ct);
    }

    public Task<GitHubComment> ExecuteCommentOnIssue(int issueNumber, string body, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(issueNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        RequireOwnBrain();
        RequireAvailable();
        var facts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = issueNumber.ToString(CultureInfo.InvariantCulture),
        };

        return ExecuteIssueWriteAsync((repo, outerCt) =>
            Policies.Guard(
                "github.issue.comment",
                1m,
                facts,
                token => _source.CommentOnIssueAsync(repo, issueNumber, body, token),
                outerCt),
            ct);
    }

    public Task<GitHubIssueState> ExecuteEditIssue(int issueNumber, string? title, string? body, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(issueNumber, 1);
        RequireOwnBrain();
        RequireAvailable();
        var facts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = issueNumber.ToString(CultureInfo.InvariantCulture),
        };

        return ExecuteIssueWriteAsync((repo, outerCt) =>
            Policies.Guard(
                "github.issue.edit",
                1m,
                facts,
                token => _source.EditIssueAsync(repo, issueNumber, title, body, token),
                outerCt),
            ct);
    }

    public Task<string[]> ExecuteAddIssueLabels(int issueNumber, string[] labels, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(issueNumber, 1);
        ArgumentNullException.ThrowIfNull(labels);
        RequireOwnBrain();
        RequireAvailable();
        var facts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = issueNumber.ToString(CultureInfo.InvariantCulture),
            ["Labels"] = string.Join(",", labels),
        };

        return ExecuteIssueWriteAsync((repo, outerCt) =>
            Policies.Guard(
                "github.issue.label",
                1m,
                facts,
                token => _source.AddIssueLabelsAsync(repo, issueNumber, labels, token),
                outerCt),
            ct);
    }

    public Task<string[]> ExecuteRemoveIssueLabel(int issueNumber, string label, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(issueNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        RequireOwnBrain();
        RequireAvailable();
        var facts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = issueNumber.ToString(CultureInfo.InvariantCulture),
            ["Label"] = label.Trim(),
        };

        return ExecuteIssueWriteAsync((repo, outerCt) =>
            Policies.Guard(
                "github.issue.label",
                1m,
                facts,
                token => _source.RemoveIssueLabelAsync(repo, issueNumber, label, token),
                outerCt),
            ct);
    }

    public Task<string[]> ExecuteAssignIssue(int issueNumber, string[] logins, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(issueNumber, 1);
        ArgumentNullException.ThrowIfNull(logins);
        RequireOwnBrain();
        RequireAvailable();
        var facts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = issueNumber.ToString(CultureInfo.InvariantCulture),
        };

        return ExecuteIssueWriteAsync((repo, outerCt) =>
            Policies.Guard(
                "github.issue.assign",
                1m,
                facts,
                token => _source.AssignIssueAsync(repo, issueNumber, logins, token),
                outerCt),
            ct);
    }

    public Task<GitHubIssueState> ExecuteSetIssueOpenState(int issueNumber, bool open, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(issueNumber, 1);
        RequireOwnBrain();
        RequireAvailable();
        var action = open ? "github.issue.reopen" : "github.issue.close";
        var facts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = issueNumber.ToString(CultureInfo.InvariantCulture),
        };

        return ExecuteIssueWriteAsync((repo, outerCt) =>
            Policies.Guard(
                action,
                1m,
                facts,
                token => _source.SetIssueOpenStateAsync(repo, issueNumber, open, token),
                outerCt),
            ct);
    }

    public Task<GitHubPrState> ExecuteGetPullRequest(int number, CancellationToken ct = default)
    {
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, token) => _source.GetPullRequestAsync(repo, number, token), ct);
    }

    public Task<GitHubPrState> ExecuteCreatePullRequest(string title, string head, string baseBranch, string body, bool draft, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(head);
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, outerCt) => Policies.Guard("github.pull-request.create", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Branch"] = head,
        }, token => _source.CreatePullRequestAsync(repo, title, head, baseBranch, body, draft, token), outerCt), ct);
    }

    public Task ExecutePushBranch(string branch, string expectedCommitSha, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(branch);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedCommitSha);
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, outerCt) => Policies.Guard("github.branch.push", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Branch"] = branch,
        }, token => _source.PushBranchAsync(repo, branch, expectedCommitSha, token), outerCt), ct);
    }

    public Task<string> ExecuteGetPullRequestDiff(GitHubPrState state, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, token) => _source.GetPullRequestDiffAsync(repo, state, token), ct);
    }

    public Task<GitHubComment> ExecuteCommentOnPullRequest(int prNumber, string body, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, outerCt) => Policies.Guard("github.issue.comment", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = prNumber.ToString(CultureInfo.InvariantCulture),
        }, token => _source.CommentOnPullRequestAsync(repo, prNumber, body, token), outerCt), ct);
    }

    public Task<GitHubComment> ExecuteReplyToReviewComment(int prNumber, long commentId, string body, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(commentId, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, outerCt) => Policies.Guard("github.review.reply", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = prNumber.ToString(CultureInfo.InvariantCulture),
        }, token => _source.ReplyToReviewCommentAsync(repo, prNumber, commentId, body, token), outerCt), ct);
    }

    public Task<GitHubReview> ExecuteSubmitReview(int prNumber, string headSha, GitHubReviewVerdict verdict, string body, GitHubInlineComment[]? comments, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(headSha);
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, outerCt) => Policies.Guard("github.review.submit", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = prNumber.ToString(CultureInfo.InvariantCulture),
            ["Verdict"] = verdict.ToString(),
        }, token => _source.SubmitReviewAsync(repo, prNumber, headSha, verdict, body, comments, token), outerCt), ct);
    }

    public Task ExecuteMarkPullRequestReadyForReview(int prNumber, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, outerCt) => Policies.Guard("github.pull-request.ready", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = prNumber.ToString(CultureInfo.InvariantCulture),
        }, token => _source.MarkPullRequestReadyForReviewAsync(repo, prNumber, token), outerCt), ct);
    }

    public Task<string> ExecuteMergePullRequest(int prNumber, GitHubMergeMethod method, string expectedHeadSha, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedHeadSha);
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, outerCt) => Policies.Guard("github.pull-request.merge", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = prNumber.ToString(CultureInfo.InvariantCulture),
        }, token => _source.MergePullRequestAsync(repo, prNumber, method, expectedHeadSha, token), outerCt), ct);
    }

    public Task ExecuteClosePullRequest(int prNumber, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(prNumber, 1);
        RequireOwnBrain();
        RequireAvailable();
        return ExecuteWithAuthAsync((repo, outerCt) => Policies.Guard("github.pull-request.close", 1m, new Dictionary<string, string>
        {
            ["Repository"] = RepositoryFact,
            ["Number"] = prNumber.ToString(CultureInfo.InvariantCulture),
        }, token => _source.ClosePullRequestAsync(repo, prNumber, token), outerCt), ct);
    }

    private Task RevokeAsync(string reason)
    {
        _verifier.Forget(FullKey);
        return MarkFailing(reason);
    }

    internal async Task ReconcileOnceAsync(CancellationToken cancellationToken)
    {
        if (Snapshot.Status != ConnectionStatus.Connected || Snapshot.RepositoryId <= 0)
        {
            return;
        }

        try
        {
            var issues = await ExecuteWithAuthAsync(
                (repo, ct) => _source.ListOpenIssuesAsync(repo, null, null, ct),
                cancellationToken).ConfigureAwait(true);

            var prs = await ExecuteWithAuthAsync(
                (repo, ct) => _source.ListOpenPullRequestsAsync(repo, null, ct),
                cancellationToken).ConfigureAwait(true);

            await SaveQuietly(Snapshot with { Issues = issues, PullRequests = prs }).ConfigureAwait(true);
            await Brain.Get<IGitHubRepoSync>(RepositoryFact)
                .ReconcileSummaries(issues, prs, Snapshot.LastWebhookAt, cancellationToken)
                .ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GetLogger().LogWarning(error, "GitHub catch-up reconcile failed for {ConnectionKey}.", FullKey);
        }
    }

    private async Task ApplyAsync(int? number, RepositoryEvent? trigger, string[] deliveries, DateTimeOffset? webhookAt, CancellationToken cancellationToken)
    {
        if (trigger?.Event is "issues" or "issue_comment")
        {
            await ApplyIssueEventAsync(trigger, deliveries, webhookAt, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (trigger?.Event == "ping")
        {
            await SaveQuietly(Snapshot with
            {
                ProcessedDeliveries = deliveries,
                LastWebhookAt = webhookAt ?? Snapshot.LastWebhookAt,
            }).ConfigureAwait(true);
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));

        var fetched = await FetchTargetedPullRequestsAsync(number, deadline.Token).ConfigureAwait(true);
        var updatedPrs = Snapshot.PullRequests.ToDictionary(static p => p.Number);
        foreach (var pr in fetched)
        {
            var previous = updatedPrs.GetValueOrDefault(pr.Number);
            var summary = pr.ToSummary();
            if (pr.IsOpen)
            {
                updatedPrs[pr.Number] = summary;
            }
            else
            {
                updatedPrs.Remove(pr.Number);
            }

            await SyncPullRequestTwinAsync(pr, previous, trigger, cancellationToken).ConfigureAwait(true);
            await Brain.Get<IGitHubRepoSync>(RepositoryFact).UpsertPrSummary(summary, cancellationToken).ConfigureAwait(true);
        }

        await SaveQuietly(Snapshot with
        {
            PullRequests = [.. updatedPrs.Values.OrderBy(static p => p.Number)],
            ProcessedDeliveries = deliveries,
            LastWebhookAt = webhookAt ?? Snapshot.LastWebhookAt,
        }).ConfigureAwait(true);
    }

    private async Task ApplyIssueEventAsync(RepositoryEvent trigger, string[] deliveries, DateTimeOffset? webhookAt, CancellationToken cancellationToken)
    {
        if (trigger.Number is not { } issueNumber || issueNumber <= 0)
        {
            await SaveQuietly(Snapshot with
            {
                ProcessedDeliveries = deliveries,
                LastWebhookAt = webhookAt ?? Snapshot.LastWebhookAt,
            }).ConfigureAwait(true);
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        var issue = await ExecuteWithAuthAsync((repo, ct) => _source.GetIssueAsync(repo, issueNumber, ct), deadline.Token).ConfigureAwait(true);
        if (issue.RepositoryId != Snapshot.RepositoryId)
        {
            await SaveQuietly(Snapshot with { ProcessedDeliveries = deliveries }).ConfigureAwait(true);
            await MarkFailing("Observed evidence belongs to a different repository.").ConfigureAwait(true);
            return;
        }

        var (action, eventId, comment) = ClassifyIssueWebhook(issue, trigger);
        var sync = Brain.Get<IGitHubIssueSync>(GitHubIssueKey.Of(RepositoryFact, issueNumber));
        await sync.ApplyInbound(
            issue,
            eventId,
            action,
            trigger.Actor ?? trigger.CommentAuthor ?? "",
            comment,
            !string.IsNullOrWhiteSpace(trigger.Label) ? [trigger.Label!] : null,
            trigger.Action == "unlabeled" ? trigger.Label : null,
            cancellationToken).ConfigureAwait(true);

        var summary = issue.ToSummary();
        var nextIssues = Snapshot.Issues.Where(i => i.Number != issueNumber).ToList();
        if (summary.IsOpen)
        {
            nextIssues.Add(summary);
        }

        await SaveQuietly(Snapshot with
        {
            Issues = [.. nextIssues.OrderBy(static i => i.Number)],
            ProcessedDeliveries = deliveries,
            LastWebhookAt = webhookAt ?? Snapshot.LastWebhookAt,
        }).ConfigureAwait(true);

        await Brain.Get<IGitHubRepoSync>(RepositoryFact).UpsertIssueSummary(summary, cancellationToken).ConfigureAwait(true);
    }

    private (string Action, string? EventId, GitHubComment? Comment) ClassifyIssueWebhook(GitHubIssueState issue, RepositoryEvent trigger)
    {
        if (trigger.Event == "issue_comment")
        {
            var commentId = trigger.CommentId ?? 0;
            var author = trigger.CommentAuthor ?? "commenter";
            var body = trigger.CommentBody ?? "";
            var createdAt = trigger.CommentCreatedAt ?? Context.Time.GetUtcNow();
            var url = !string.IsNullOrWhiteSpace(trigger.CommentUrl)
                ? trigger.CommentUrl!
                : $"{issue.Url}#issuecomment-{commentId}";
            var comment = commentId > 0
                ? new GitHubComment(
                    commentId,
                    author,
                    body,
                    GitHubIssueState.FenceUntrustedComment(RepositoryFact, Snapshot.RepositoryId, issue.Number, commentId, author, body),
                    url,
                    createdAt)
                : null;
            var eventId = commentId > 0
                ? GitHubTwinEvents.IssueCommented(commentId)
                : $"issue-comment:{issue.Number}:{trigger.BodyHash[..Math.Min(12, trigger.BodyHash.Length)]}";
            return ("commented", eventId, comment);
        }

        return trigger.Action switch
        {
            "opened" => ("opened", GitHubTwinEvents.IssueOpened(issue.Number), null),
            "reopened" => ("reopened", GitHubTwinEvents.IssueReopened(issue.Number), null),
            "edited" => ("edited", GitHubTwinEvents.IssueEdited(issue.Number, issue.Title, issue.Body), null),
            "labeled" => (
                "labeled",
                !string.IsNullOrWhiteSpace(trigger.Label)
                    ? GitHubTwinEvents.IssueLabeled(issue.Number, trigger.Label!)
                    : $"issue:{issue.Number}:labeled:{string.Join(',', issue.Labels.Order(StringComparer.OrdinalIgnoreCase))}",
                null),
            "closed" => ("closed", GitHubTwinEvents.IssueClosed(issue.Number), null),
            _ => (trigger.Action ?? "updated", null, null),
        };
    }

    private async Task SyncPullRequestTwinAsync(
        GitHubPrState pr,
        GitHubPrSummary? previous,
        RepositoryEvent? trigger,
        CancellationToken cancellationToken)
    {
        var sync = Brain.Get<IGitHubPullRequestSync>(GitHubPullRequestKey.Of(RepositoryFact, pr.Number));
        var actor = trigger?.Actor ?? trigger?.MergedBy ?? trigger?.CommentAuthor ?? pr.Author;

        if (trigger?.Number == pr.Number)
        {
            if (trigger.Event == "pull_request_review")
            {
                var reviewId = trigger.ReviewId ?? 0;
                var reviewer = trigger.CommentAuthor ?? "reviewer";
                var body = trigger.ReviewBody ?? "";
                var verdict = GitHubRepositorySource.ParseReviewVerdict(trigger.ReviewState);
                var sha = trigger.ReviewCommitSha ?? pr.HeadSha;
                var review = reviewId > 0
                    ? new GitHubReview(
                        reviewId,
                        reviewer,
                        verdict,
                        body,
                        GitHubPrState.FenceUntrustedReview(RepositoryFact, Snapshot.RepositoryId, pr.Number, reviewId, reviewer, body),
                        sha,
                        trigger.ReviewSubmittedAt ?? Context.Time.GetUtcNow(),
                        trigger.ReviewUrl ?? "")
                    : null;
                var reviewEventId = reviewId > 0
                    ? GitHubTwinEvents.PrReviewed(reviewId)
                    : $"pr-review:{pr.Number}:{trigger.BodyHash[..Math.Min(12, trigger.BodyHash.Length)]}";
                await sync.ApplyInbound(pr, reviewEventId, "reviewed", reviewer, review, null, null, cancellationToken).ConfigureAwait(true);
                return;
            }

            if (trigger.Event is GitHubWebhookHandler.PullRequestCommentEvent or "pull_request_review_comment")
            {
                var commentId = trigger.CommentId ?? 0;
                var author = trigger.CommentAuthor ?? "commenter";
                var body = trigger.CommentBody ?? "";
                var comment = commentId > 0
                    ? new GitHubComment(
                        commentId,
                        author,
                        body,
                        GitHubIssueState.FenceUntrustedComment(RepositoryFact, Snapshot.RepositoryId, pr.Number, commentId, author, body),
                        trigger.CommentUrl ?? "",
                        trigger.CommentCreatedAt ?? Context.Time.GetUtcNow(),
                        trigger.CommentPath,
                        trigger.CommentLine)
                    : null;
                var commentEventId = commentId > 0
                    ? GitHubTwinEvents.PrCommented(commentId)
                    : $"pr-comment:{pr.Number}:{trigger.BodyHash[..Math.Min(12, trigger.BodyHash.Length)]}";
                await sync.ApplyInbound(pr, commentEventId, "commented", author, null, comment, null, cancellationToken).ConfigureAwait(true);
                return;
            }

            if (trigger.Event == "pull_request")
            {
                var prEvent = trigger.Action switch
                {
                    "opened" => ("opened", GitHubTwinEvents.PrOpened(pr.Number)),
                    "reopened" => ("reopened", GitHubTwinEvents.PrReopened(pr.Number)),
                    "synchronize" => ("synchronized", GitHubTwinEvents.PrSynchronized(pr.Number, pr.HeadSha)),
                    "closed" when trigger.Merged || pr.Merged => ("merged", GitHubTwinEvents.PrMerged(pr.Number)),
                    "closed" => ("closed", GitHubTwinEvents.PrClosed(pr.Number)),
                    "ready_for_review" => ("ready_for_review", GitHubTwinEvents.PrReady(pr.Number, pr.HeadSha)),
                    _ => (trigger.Action ?? "updated", $"pr:{pr.Number}:{trigger.Action}:{pr.Revision}"),
                };
                await sync.ApplyInbound(pr, prEvent.Item2, prEvent.Item1, actor, null, null, trigger.RequestedReviewer, cancellationToken).ConfigureAwait(true);
                return;
            }
        }

        // Check events or catch-up: detect opened, synchronized, or checks_changed.
        if (previous is null)
        {
            await sync.ApplyInbound(pr, GitHubTwinEvents.PrOpened(pr.Number), "opened", actor, null, null, null, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (!string.Equals(previous.HeadSha, pr.HeadSha, StringComparison.Ordinal))
        {
            await sync.ApplyInbound(pr, GitHubTwinEvents.PrSynchronized(pr.Number, pr.HeadSha), "synchronized", actor, null, null, null, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (previous.IsDraft && !pr.IsDraft)
        {
            await sync.ApplyInbound(pr, GitHubTwinEvents.PrReady(pr.Number, pr.HeadSha), "ready_for_review", actor, null, null, null, cancellationToken).ConfigureAwait(true);
            return;
        }

        if (!string.Equals(previous.CiStatus, pr.CiStatus, StringComparison.Ordinal)
            || trigger?.Event is "check_run" or "check_suite" or "status" or "workflow_run")
        {
            await sync.ApplyInbound(pr, GitHubTwinEvents.PrChecksChanged(pr.Number, pr.CiRevision), "checks_changed", actor, null, null, null, cancellationToken).ConfigureAwait(true);
            return;
        }

        await sync.ApplyInbound(pr, null, "updated", actor, null, null, null, cancellationToken).ConfigureAwait(true);
    }

    private Task<IReadOnlyList<GitHubPrState>> FetchTargetedPullRequestsAsync(int? number, CancellationToken token)
        => ExecuteWithAuthAsync<IReadOnlyList<GitHubPrState>>(async (repository, ct) =>
        {
            if (number is { } selected)
            {
                return [await _source.GetPullRequestAsync(repository, selected, ct).ConfigureAwait(true)];
            }

            var open = await _source.ListOpenPullRequestsAsync(repository, null, ct).ConfigureAwait(true);
            var numbers = open.Select(static p => p.Number)
                .Concat(Snapshot.PullRequests.Where(static p => p.IsOpen).Select(static p => p.Number))
                .Distinct()
                .ToArray();

            var states = new List<GitHubPrState>(numbers.Length);
            foreach (var prNumber in numbers)
            {
                states.Add(await _source.GetPullRequestAsync(repository, prNumber, ct).ConfigureAwait(true));
            }

            return states;
        }, token);

    private Task<T> ExecuteWithAuthAsync<T>(Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        var repository = Repository;
        if (!repository.IsDirectToken)
        {
            return action(repository, ct);
        }

        return UseCredentialAsync(async (credential, token) =>
        {
            using var scope = GitHubCredentialScope.UsePersonalAccessToken(repository.Key, credential.Value);
            return await action(repository, token).ConfigureAwait(true);
        }, ct);
    }

    private Task ExecuteWithAuthAsync(Func<GitHubRepository, CancellationToken, Task> action, CancellationToken ct)
        => ExecuteWithAuthAsync<bool>(async (repo, token) =>
        {
            await action(repo, token).ConfigureAwait(true);
            return true;
        }, ct);

    private Task<T> ExecuteIssueWriteAsync<T>(Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct)
        => Broker is { } broker && IsDirectAuth && !IsPatAuth && Snapshot.BrokerInstallationId is > 0 && Snapshot.RepositoryId > 0
            ? ExecuteAsBotAsync(broker, Snapshot.BrokerInstallationId.Value, action, ct)
            : ExecuteWithAuthAsync(action, ct);

    private async Task<T> ExecuteAsBotAsync<T>(IIntegrationCloudBroker broker, long installationId, Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        BrokerInstallationToken token;
        try
        {
            if (!await broker.IsAvailableAsync(ct).ConfigureAwait(true))
            {
                return await ExecuteWithAuthAsync(action, ct).ConfigureAwait(true);
            }

            token = await broker.InstallationTokenAsync(new BrokerInstallationTokenRequest(installationId, [Snapshot.RepositoryId]), ct).ConfigureAwait(true);
        }
        catch (HttpRequestException error)
        {
            GetLogger().LogWarning(error, "The cloud did not mint a bot token for {ConnectionKey}; writing as the signed-in user.", FullKey);
            return await ExecuteWithAuthAsync(action, ct).ConfigureAwait(true);
        }

        var repository = Repository;
        using var scope = GitHubCredentialScope.UsePersonalAccessToken(repository.Key, token.Token);
        return await action(repository, ct).ConfigureAwait(true);
    }

    private async Task FinalizeDirectPatConnectAsync()
    {
        try
        {
            await UseCredentialAsync<bool>(async (credential, _) =>
            {
                var (token, target) = ParseDirectConnectPayload(credential.Value);
                await ApplyDirectAuthAsync("pat", token, target, sealTokenAsValueSecret: true).ConfigureAwait(true);
                return true;
            }, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await SaveQuietly(Snapshot with
            {
                Secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal),
            }).ConfigureAwait(true);
            await MarkFailing(error.Message).ConfigureAwait(true);
            throw;
        }
    }

    private IGitHubHookApi Hooks => ServiceProvider?.GetService(typeof(IGitHubHookApi)) as IGitHubHookApi
        ?? throw new InvalidOperationException("No GitHub hook API is registered.");

    protected override HookOwners Owners => GitHubHookKeys.Owners;

    protected override HookFields Hook => new(Snapshot.HookId, Snapshot.HookUrl, Snapshot.ProcessedDeliveries);

    protected override bool CanHook => Snapshot.Status == ConnectionStatus.Connected && Snapshot.RepositoryId > 0;

    protected override bool OwnsHook => IsDirectAuth;

    protected override GitHubRepositoryState WithNewHook(IReadOnlyDictionary<string, SealedSecret> secrets, string hook)
        => Snapshot with { Secrets = secrets, HookId = hook, HookUrl = null };

    protected override async Task RegisterHookAsync(Uri url)
    {
        if (!IsPatAuth && Broker is { } broker && await broker.IsAvailableAsync().ConfigureAwait(true))
        {
            GitHubHookRegistered? registered = null;
            try
            {
                registered = await UseCredentialAsync<GitHubHookRegistered?>(async (credential, ct) =>
                {
                    if (!credential.Value.StartsWith("ghu_", StringComparison.Ordinal)) { return null; }
                    var installation = await _access.ResolveInstallationAsync(credential.Value, Snapshot.Owner, Snapshot.Name, ct).ConfigureAwait(true);
                    return installation is { } installationId
                        ? await broker.RegisterGitHubHookAsync(new GitHubHookRegistration(installationId, url.AbsoluteUri, credential.Value), ct).ConfigureAwait(true)
                        : null;
                }, CancellationToken.None).ConfigureAwait(true);
            }
            catch (HttpRequestException error)
            {
                GetLogger().LogWarning(error, "IntoChat Cloud did not register the hook of {ConnectionKey}; trying a repository webhook.", FullKey);
            }

            if (registered is not null)
            {
                await SaveQuietly(Snapshot with { BrokerInstallationId = registered.InstallationId, HookUrl = url.AbsoluteUri }).ConfigureAwait(true);
                return;
            }
        }

        var secret = await OpenHookSecretAsync().ConfigureAwait(true);
        var hookId = await UseCredentialAsync<long?>(async (credential, ct) =>
            Snapshot.RepositoryHookId is { } existing && await Hooks.UpdateRepositoryHookAsync(credential.Value, Repository, existing, url, secret, ct).ConfigureAwait(true)
                ? existing
                : await Hooks.CreateRepositoryHookAsync(credential.Value, Repository, url, secret, ct).ConfigureAwait(true),
            CancellationToken.None).ConfigureAwait(true);
        if (hookId is null)
        {
            GetLogger().LogWarning("GitHub refused a webhook for {ConnectionKey}: live updates need permission to manage the repository's webhooks.", FullKey);
        }

        await SaveQuietly(Snapshot with { RepositoryHookId = hookId, BrokerInstallationId = null, HookUrl = hookId is null ? null : url.AbsoluteUri }).ConfigureAwait(true);
    }

    protected override async Task CatchUpAsync()
    {
        var since = Snapshot.LastWebhookAt ?? Context.Time.GetUtcNow() - Webhook.GitHubHooks.DeliveryRetention;
        try
        {
            if (Snapshot.BrokerInstallationId is { } installation && Broker is { } broker && await broker.IsAvailableAsync().ConfigureAwait(true))
            {
                await broker.CatchUpGitHubAsync(installation, since).ConfigureAwait(true);
            }
            else if (Snapshot.RepositoryHookId is { } hookId && IsDirectAuth)
            {
                await UseCredentialAsync((credential, ct) => Hooks.RedeliverRepositoryHookAsync(credential.Value, Repository, hookId, since, ct), CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is HttpRequestException or GitHubUnavailableException or GitHubAccessDeniedException)
        {
            GetLogger().LogWarning(error, "Asking for missed deliveries of {ConnectionKey} failed; the reconcile still runs.", FullKey);
        }

        await ReconcileOnceAsync(CancellationToken.None).ConfigureAwait(true);
    }

    private async Task RefreshSiblingAsync(NeuronId sibling)
    {
        using (Owners.AsModule(ServiceProvider, Key.Brain))
        {
            var target = HookOwners.Neuron<IGitHubInbound>(ServiceProvider, sibling) ?? Brain.Get<IGitHubInbound>(sibling);
            await target.RefreshHook(force: true).ConfigureAwait(true);
        }
    }

    private async Task RemoveHookAsync()
    {
        try
        {
            if (Snapshot.BrokerInstallationId is { } installation && Broker is { } broker && await broker.IsAvailableAsync().ConfigureAwait(true))
            {
                await broker.UnregisterGitHubHookAsync(installation).ConfigureAwait(true);
                foreach (var sibling in await Owners.ReadAsync(ServiceProvider, Owners.HooksKey).ConfigureAwait(true))
                {
                    if (sibling != FullKey && sibling.StartsWith(Key.Brain + "/", StringComparison.Ordinal))
                    {
                        await RefreshSiblingAsync(Owners.ConnectionOf(sibling)).ConfigureAwait(true);
                    }
                }
            }
            else if (Snapshot.RepositoryHookId is { } hookId)
            {
                await UseCredentialAsync<bool>(async (credential, ct) =>
                {
                    await Hooks.DeleteRepositoryHookAsync(credential.Value, Repository, hookId, ct).ConfigureAwait(true);
                    return true;
                }, CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GetLogger().LogWarning(error, "Removing the hook of {ConnectionKey} failed; GitHub drops deliveries the hooks route no longer knows.", FullKey);
        }

        await ForgetHookAsync().ConfigureAwait(true);

        var secrets = new Dictionary<string, SealedSecret>(Snapshot.Secrets, StringComparer.Ordinal);
        secrets.Remove(HookSecretName);
        await SaveQuietly(Snapshot with { Secrets = secrets, HookId = null, HookUrl = null, RepositoryHookId = null, BrokerInstallationId = null }).ConfigureAwait(true);
    }

    private string? ExistingOrDerivedTarget()
    {
        if (!string.IsNullOrWhiteSpace(Snapshot.Owner) && !string.IsNullOrWhiteSpace(Snapshot.Name))
        {
            return $"{Snapshot.Owner}/{Snapshot.Name}";
        }

        var decoded = Uri.UnescapeDataString(Key.Connection);
        return decoded.Contains('/', StringComparison.Ordinal) ? decoded : null;
    }

    internal static (string Token, string? Target) ParseDirectConnectPayload(string rawValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawValue);
        var trimmed = rawValue.Trim();

        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var token = TryReadJsonString(doc.RootElement, "token", "access_token", "accessToken", "pat");
                    if (string.IsNullOrWhiteSpace(token))
                    {
                        throw new GitHubUnavailableException("Provide a non-empty GitHub personal access token.");
                    }

                    var target = TryReadJsonString(doc.RootElement, "repo", "repository", "target");
                    return (token.Trim(), target?.Trim());
                }
            }
            catch (JsonException)
            {
                throw new GitHubUnavailableException("Invalid JSON payload for GitHub PAT connection.");
            }
        }

        var pipeIdx = trimmed.IndexOf('|');
        if (pipeIdx > 0 && pipeIdx < trimmed.Length - 1)
        {
            var left = trimmed[..pipeIdx].Trim();
            var right = trimmed[(pipeIdx + 1)..].Trim();
            if (left.Contains('/', StringComparison.Ordinal) && right.Length > 0)
            {
                return (right, left);
            }
        }

        return (trimmed, null);
    }

    internal static bool IsGitHubUserOrPatToken(string? token)
        => !string.IsNullOrWhiteSpace(token)
            && (token.StartsWith("gho_", StringComparison.Ordinal)
                || token.StartsWith("ghu_", StringComparison.Ordinal)
                || token.StartsWith("github_pat_", StringComparison.Ordinal)
                || token.StartsWith("ghp_", StringComparison.Ordinal));

    private static bool IsUserOAuthGrant(OAuthGrant grant)
        => string.Equals(grant.AuthMethodId, "user-oauth", StringComparison.OrdinalIgnoreCase)
        || string.Equals(TryExtractJsonProperty(grant.Response, "auth_kind", "authKind", "mode"), "user-oauth", StringComparison.OrdinalIgnoreCase);

    private static string? TryExtractJsonProperty(string? json, params string[] keys)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? TryReadJsonString(doc.RootElement, keys) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TryReadJsonString(JsonElement obj, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (obj.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String)
            {
                return val.GetString();
            }
        }

        return null;
    }

    private static bool IsPersonalAccessTokenGrant(OAuthGrant grant)
        => string.Equals(grant.AuthMethodId, "pat", StringComparison.OrdinalIgnoreCase)
        || grant.AccessToken.StartsWith("github_pat_", StringComparison.Ordinal)
        || grant.AccessToken.StartsWith("ghp_", StringComparison.Ordinal)
        || string.Equals(TryExtractJsonProperty(grant.Response, "auth_kind", "authKind", "mode"), "pat", StringComparison.OrdinalIgnoreCase);

    private static string? TryExtractTargetFromResponse(string? response)
        => TryExtractJsonProperty(response, "target", "repository", "repo");

    private void RequireAvailable()
    {
        if (Snapshot.Status != ConnectionStatus.Connected)
        {
            throw new GitHubAccessDeniedException("Reconnect repository access before reading evidence.");
        }
    }

    private void RequireOwnBrain()
    {
        if (Context.Caller is not { } caller
            || (caller.Actor is not Actor.Kernel && caller.Brain.Value != Key.Brain))
        {
            throw new UnauthorizedAccessException($"Only the owning brain can deliver to connection github/{Key.Connection}.");
        }
    }
}
