using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Integrations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal static partial class GitHubGrantFlow
{
    public static async Task<OAuthGrant> AcceptGrantAsync(
        GitHubRepositoryNeuron neuron, IGitHubUserAccess access, IGitHubInstallationVerifier verifier,
        GitHubAppRegistration registration, OAuthGrant grant)
    {
        if (GitHubAuthBinder.IsPersonalAccessTokenGrant(grant))
        {
            await ApplyDirectAuthAsync(neuron, access, verifier, "pat", grant.AccessToken, grant.Target, responseMetadata: grant.Response).ConfigureAwait(true);
            return grant with { RefreshToken = null, ExpiresAt = null };
        }

        var appId = GitHubAuthBinder.IsUserOAuthGrant(grant) ? null : await registration.ReadAppIdAsync(CancellationToken.None).ConfigureAwait(true);
        if (appId is null)
        {
            await ApplyDirectAuthAsync(neuron, access, verifier, "user-oauth", grant.AccessToken, grant.Target, responseMetadata: grant.Response).ConfigureAwait(true);
            return grant;
        }

        var target = grant.Target ?? throw new GitHubUnavailableException("Choose one GitHub repository.");
        var resolved = (await access.ResolveAsync(grant.AccessToken, appId.Value, target, CancellationToken.None).ConfigureAwait(true)) with { Key = neuron.Host.FullKey, AuthKind = "app" };
        await verifier.VerifyAsync(resolved, CancellationToken.None).ConfigureAwait(true);
        await GitHubRepositoryIndexCoordinator.RemoveStaleAsync(neuron.Host.ServiceProvider, neuron.Host.FullKey, neuron.Host.Snapshot.InstallationId, neuron.Host.Snapshot.RepositoryId, resolved.InstallationId, resolved.RepositoryId).ConfigureAwait(true);
        await neuron.Host.SaveQuietlyAsync(GitHubAuthBinder.BuildConnectedState(neuron.Host.Snapshot, resolved, "app")).ConfigureAwait(true);
        return grant with { AccessToken = "installation", RefreshToken = null, ExpiresAt = null };
    }

    public static async Task ApplyDirectAuthAsync(
        GitHubRepositoryNeuron neuron, IGitHubUserAccess access, IGitHubInstallationVerifier verifier,
        string authKind, string token, string? explicitTarget, string? responseMetadata = null, bool sealTokenAsValueSecret = false)
    {
        var effectiveTarget = explicitTarget
            ?? GitHubAuthBinder.TryExtractTargetFromResponse(responseMetadata)
            ?? GitHubAuthBinder.ExistingOrDerivedTarget(neuron.Host.Snapshot, neuron.Host.Key.Connection)
            ?? throw new GitHubUnavailableException("Choose one GitHub repository.");
        var resolved = (await access.ResolvePersonalAccessTokenAsync(token, effectiveTarget, CancellationToken.None).ConfigureAwait(true)) with { Key = neuron.Host.FullKey, AuthKind = authKind };
        using (GitHubCredentialScope.UsePersonalAccessToken(neuron.Host.FullKey, token)) { await verifier.VerifyAsync(resolved, CancellationToken.None).ConfigureAwait(true); }
        await GitHubRepositoryIndexCoordinator.RemoveStaleAsync(neuron.Host.ServiceProvider, neuron.Host.FullKey, neuron.Host.Snapshot.InstallationId, neuron.Host.Snapshot.RepositoryId, 0, resolved.RepositoryId).ConfigureAwait(true);
        Dictionary<string, SealedSecret>? updatedSecrets = sealTokenAsValueSecret
            ? new(neuron.Host.Snapshot.Secrets, StringComparer.Ordinal) { [GitHubRepositoryNeuron.ValueSecretName] = await neuron.SealValueSecretAsync(token).ConfigureAwait(true) }
            : null;
        await neuron.Host.SaveQuietlyAsync(GitHubAuthBinder.BuildConnectedState(neuron.Host.Snapshot, resolved, authKind, updatedSecrets)).ConfigureAwait(true);
    }

    public static async Task OnConnectedAsync(GitHubRepositoryNeuron neuron, IGitHubUserAccess access, IGitHubInstallationVerifier verifier)
    {
        var snapshot = neuron.Host.Snapshot;
        if (string.Equals(snapshot.AuthMethodId, "pat", StringComparison.OrdinalIgnoreCase) && snapshot.Secrets.ContainsKey(GitHubRepositoryNeuron.ValueSecretName))
        {
            await FinalizeDirectPatConnectAsync(neuron, access, verifier).ConfigureAwait(true);
        }

        snapshot = neuron.Host.Snapshot;
        await GitHubRepositoryIndexCoordinator.RegisterConnectedAsync(neuron.Host.ServiceProvider, neuron.Host.FullKey, snapshot.InstallationId, snapshot.RepositoryId, neuron.IsDirectAuth).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(snapshot.Owner) && !string.IsNullOrWhiteSpace(snapshot.Name))
        {
            await neuron.Host.Brain.Get<IGitHubRepositoryIndex>(IGitHubRepositoryIndex.RepoOwnerRelativeKey(snapshot.Owner, snapshot.Name)).Add(neuron.Host.FullKey).ConfigureAwait(true);
            await neuron.Host.Brain.Get<IGitHubRepoSync>(neuron.RepositoryFact).SyncMetadata(new GitHubRepoState { RepositoryId = snapshot.RepositoryId, Owner = snapshot.Owner, Name = snapshot.Name, Connected = true, ConnectionKey = neuron.Host.FullKey }).ConfigureAwait(true);
        }

        if (neuron.IsDirectAuth) { await GitHubRepositoryNeuron.McpBinding.BindAsync(neuron.Host.Id.Brain, neuron.Host.UseConnectionCredentialAsync, neuron.Host.Brain.Get<IConnection>, neuron.Host.Logger).ConfigureAwait(true); }
        await neuron.RefreshRepoHookAsync(force: true).ConfigureAwait(true);
    }

    public static async Task OnDisconnectedAsync(
        GitHubRepositoryNeuron neuron, IGitHubInstallationVerifier verifier, GitHubHookLifecycle hookLifecycle, Func<string, Task<bool>> rebindAsync)
    {
        var snapshot = neuron.Host.Snapshot;
        verifier.Forget(neuron.Host.FullKey);
        await GitHubRepositoryIndexCoordinator.UnregisterDisconnectedAsync(neuron.Host.ServiceProvider, neuron.Host.FullKey, snapshot.InstallationId, snapshot.RepositoryId).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(snapshot.Owner) && !string.IsNullOrWhiteSpace(snapshot.Name))
        {
            await neuron.Host.Brain.Get<IGitHubRepositoryIndex>(IGitHubRepositoryIndex.RepoOwnerRelativeKey(snapshot.Owner, snapshot.Name)).Remove(neuron.Host.FullKey).ConfigureAwait(true);
            await neuron.Host.Brain.Get<IGitHubRepoSync>(neuron.RepositoryFact).SyncMetadata(new GitHubRepoState { RepositoryId = snapshot.RepositoryId, Owner = snapshot.Owner, Name = snapshot.Name, Connected = false, ConnectionKey = "" }).ConfigureAwait(true);
        }

        await GitHubRepositoryNeuron.McpBinding.ReleaseAsync(neuron.Host.Id.Brain, neuron.Host.Key.Connection, neuron.Host.Brain.Get<IConnectionCatalog>, neuron.Host.Brain.Get<IConnection>, rebindAsync, neuron.Host.Logger).ConfigureAwait(true);
        await hookLifecycle.RemoveHookAsync(GitHubRepositoryNeuron.ValueSecretName == "value" ? "hook-secret" : "hook-secret").ConfigureAwait(true);
    }

    public static async Task<T> ExecuteAsBotAsync<T>(
        GitHubRepositoryNeuron neuron, IIntegrationCloudBroker broker, long installationId, Func<GitHubRepository, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        BrokerInstallationToken token;
        try
        {
            if (!await broker.IsAvailableAsync(ct).ConfigureAwait(true)) { return await neuron.ExecuteWithAuthAsync(action, ct).ConfigureAwait(true); }
            token = await broker.InstallationTokenAsync(new BrokerInstallationTokenRequest(installationId, [neuron.Host.Snapshot.RepositoryId]), ct).ConfigureAwait(true);
        }
        catch (HttpRequestException error)
        {
            WarnBotTokenMintFailed(neuron.Host.Logger, error, neuron.Host.FullKey);
            return await neuron.ExecuteWithAuthAsync(action, ct).ConfigureAwait(true);
        }

        var repository = neuron.Repository;
        using var scope = GitHubCredentialScope.UsePersonalAccessToken(repository.Key, token.Token);
        return await action(repository, ct).ConfigureAwait(true);
    }

    public static Task<GitHubTwinResult> ExecuteQueryAsync(IGitHubRepositorySource source, GitHubRepository repo, GitHubTwinOp op, CancellationToken token) => op.Kind switch
    {
        GitHubTwinOpKind.GetDefaultBranch => GetDefaultBranchAsync(source, repo, token),
        GitHubTwinOpKind.ListOpenIssues => ListOpenIssuesAsync(source, repo, op, token),
        GitHubTwinOpKind.ListOpenPullRequests => ListOpenPullRequestsAsync(source, repo, op, token),
        GitHubTwinOpKind.GetIssue => GetIssueAsync(source, repo, op, token),
        GitHubTwinOpKind.GetPullRequest => GetPullRequestAsync(source, repo, op, token),
        GitHubTwinOpKind.GetPullRequestDiff => GetPullRequestDiffAsync(source, repo, op, token),
        _ => throw new ArgumentOutOfRangeException(nameof(op), op.Kind, "Unsupported GitHub query."),
    };

    private static async Task<GitHubTwinResult> GetDefaultBranchAsync(IGitHubRepositorySource source, GitHubRepository repo, CancellationToken token)
        => new(Text: await source.GetDefaultBranchAsync(repo, token).ConfigureAwait(true));
    private static async Task<GitHubTwinResult> ListOpenIssuesAsync(IGitHubRepositorySource source, GitHubRepository repo, GitHubTwinOp op, CancellationToken token)
        => new(IssueSummaries: await source.ListOpenIssuesAsync(repo, op.TextA, op.TextB, token).ConfigureAwait(true));
    private static async Task<GitHubTwinResult> ListOpenPullRequestsAsync(IGitHubRepositorySource source, GitHubRepository repo, GitHubTwinOp op, CancellationToken token)
        => new(PrSummaries: await source.ListOpenPullRequestsAsync(repo, op.TextA, token).ConfigureAwait(true));
    private static async Task<GitHubTwinResult> GetIssueAsync(IGitHubRepositorySource source, GitHubRepository repo, GitHubTwinOp op, CancellationToken token)
        => new(Issue: await source.GetIssueAsync(repo, op.Number, token).ConfigureAwait(true));
    private static async Task<GitHubTwinResult> GetPullRequestAsync(IGitHubRepositorySource source, GitHubRepository repo, GitHubTwinOp op, CancellationToken token)
        => new(PullRequest: await source.GetPullRequestAsync(repo, op.Number, token).ConfigureAwait(true));
    private static async Task<GitHubTwinResult> GetPullRequestDiffAsync(IGitHubRepositorySource source, GitHubRepository repo, GitHubTwinOp op, CancellationToken token)
        => new(Text: await source.GetPullRequestDiffAsync(repo, op.PrState!, token).ConfigureAwait(true));

    private static async Task FinalizeDirectPatConnectAsync(GitHubRepositoryNeuron neuron, IGitHubUserAccess access, IGitHubInstallationVerifier verifier)
    {
        try
        {
            await neuron.Host.UseConnectionCredentialAsync<bool>(async (credential, _) =>
            {
                var (token, target) = GitHubAuthBinder.ParseDirectConnectPayload(credential.Value);
                await ApplyDirectAuthAsync(neuron, access, verifier, "pat", token, target, sealTokenAsValueSecret: true).ConfigureAwait(true);
                return true;
            }, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await neuron.Host.SaveQuietlyAsync(neuron.Host.Snapshot with { Secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal) }).ConfigureAwait(true);
            await neuron.Host.MarkFailingAsync(error.Message).ConfigureAwait(true);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cloud did not mint a bot token for {ConnectionKey}; writing as the signed-in user.")]
    private static partial void WarnBotTokenMintFailed(ILogger logger, Exception exception, string connectionKey);
}
