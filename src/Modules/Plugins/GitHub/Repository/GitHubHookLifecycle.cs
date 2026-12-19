using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Integrations;
using IntoChat.OS.Modules.Microsoft.GitHub.Webhook;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal sealed partial class GitHubHookLifecycle(
    IGitHubConnectionHost host,
    IGitHubUserAccess access,
    IGitHubHookApi? hooks,
    IIntegrationCloudBroker? broker,
    GitHubWebhookProcessor webhooks)
{
    private IGitHubHookApi HookApi => hooks ?? throw new InvalidOperationException("No GitHub hook API is registered.");

    public async Task RegisterHookAsync(Uri url)
    {
        if (!host.IsPatAuth && broker is not null && await broker.IsAvailableAsync().ConfigureAwait(true)
            && await TryRegisterBrokerHookAsync(broker, url).ConfigureAwait(true))
        {
            return;
        }

        var secret = await host.OpenConnectionHookSecretAsync().ConfigureAwait(true);
        var hookId = await host.UseConnectionCredentialAsync<long?>(async (credential, ct) =>
            host.Snapshot.RepositoryHookId is { } existing && await HookApi.UpdateRepositoryHookAsync(credential.Value, host.Repository, existing, url, secret, ct).ConfigureAwait(true)
                ? existing
                : await HookApi.CreateRepositoryHookAsync(credential.Value, host.Repository, url, secret, ct).ConfigureAwait(true),
            CancellationToken.None).ConfigureAwait(true);
        if (hookId is null) { WarnWebhookRefused(host.Logger, host.FullKey); }
        await host.SaveQuietlyAsync(host.Snapshot with { RepositoryHookId = hookId, BrokerInstallationId = null, HookUrl = hookId is null ? null : url.AbsoluteUri }).ConfigureAwait(true);
    }

    private async Task<bool> TryRegisterBrokerHookAsync(IIntegrationCloudBroker cloud, Uri url)
    {
        GitHubHookRegistered? registered = null;
        try
        {
            registered = await host.UseConnectionCredentialAsync<GitHubHookRegistered?>(async (credential, ct) =>
            {
                if (!credential.Value.StartsWith("ghu_", StringComparison.Ordinal)) { return null; }
                var installation = await access.ResolveInstallationAsync(credential.Value, host.Snapshot.Owner, host.Snapshot.Name, ct).ConfigureAwait(true);
                return installation is { } installationId
                    ? await cloud.RegisterGitHubHookAsync(new GitHubHookRegistration(installationId, url.AbsoluteUri, credential.Value), ct).ConfigureAwait(true)
                    : null;
            }, CancellationToken.None).ConfigureAwait(true);
        }
        catch (HttpRequestException error)
        {
            WarnBrokerRegisterFailed(host.Logger, error, host.FullKey);
        }

        if (registered is null) { return false; }
        await host.SaveQuietlyAsync(host.Snapshot with { BrokerInstallationId = registered.InstallationId, HookUrl = url.AbsoluteUri }).ConfigureAwait(true);
        return true;
    }

    public async Task CatchUpAsync()
    {
        var since = host.Snapshot.LastWebhookAt ?? host.Time.GetUtcNow() - GitHubHooks.DeliveryRetention;
        try
        {
            if (host.Snapshot.BrokerInstallationId is { } installation && broker is not null && await broker.IsAvailableAsync().ConfigureAwait(true))
            {
                await broker.CatchUpGitHubAsync(installation, since).ConfigureAwait(true);
            }
            else if (host.Snapshot.RepositoryHookId is { } hookId && host.IsDirectAuth)
            {
                await host.UseConnectionCredentialAsync((credential, ct) => HookApi.RedeliverRepositoryHookAsync(credential.Value, host.Repository, hookId, since, ct), CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is HttpRequestException or GitHubUnavailableException or GitHubAccessDeniedException)
        {
            WarnCatchUpFailed(host.Logger, error, host.FullKey);
        }

        await webhooks.ReconcileOnceAsync(CancellationToken.None).ConfigureAwait(true);
    }

    public async Task RemoveHookAsync(string hookSecretName)
    {
        try
        {
            if (host.Snapshot.BrokerInstallationId is { } installation && broker is not null && await broker.IsAvailableAsync().ConfigureAwait(true))
            {
                await UnregisterBrokerAndSiblingsAsync(broker, installation).ConfigureAwait(true);
            }
            else if (host.Snapshot.RepositoryHookId is { } hookId)
            {
                await host.UseConnectionCredentialAsync<bool>(async (credential, ct) =>
                {
                    await HookApi.DeleteRepositoryHookAsync(credential.Value, host.Repository, hookId, ct).ConfigureAwait(true);
                    return true;
                }, CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnRemoveHookFailed(host.Logger, error, host.FullKey);
        }

        await host.ForgetConnectionHookAsync().ConfigureAwait(true);
        var secrets = new Dictionary<string, SealedSecret>(host.Snapshot.Secrets, StringComparer.Ordinal);
        secrets.Remove(hookSecretName);
        await host.SaveQuietlyAsync(host.Snapshot with { Secrets = secrets, HookId = null, HookUrl = null, RepositoryHookId = null, BrokerInstallationId = null }).ConfigureAwait(true);
    }

    private async Task UnregisterBrokerAndSiblingsAsync(IIntegrationCloudBroker cloud, long installation)
    {
        await cloud.UnregisterGitHubHookAsync(installation).ConfigureAwait(true);
        foreach (var sibling in await GitHubHookKeys.Owners.ReadAsync(host.ServiceProvider, GitHubHookKeys.Owners.HooksKey).ConfigureAwait(true))
        {
            if (sibling != host.FullKey && sibling.StartsWith(host.Key.Brain + "/", StringComparison.Ordinal))
            {
                await host.RebindSiblingAsync(GitHubHookKeys.Owners.ConnectionOf(sibling)).ConfigureAwait(true);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "IntoChat Cloud did not register the hook of {ConnectionKey}; trying a repository webhook.")]
    private static partial void WarnBrokerRegisterFailed(ILogger logger, Exception exception, string connectionKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub refused a webhook for {ConnectionKey}: live updates need permission to manage the repository's webhooks.")]
    private static partial void WarnWebhookRefused(ILogger logger, string connectionKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Asking for missed deliveries of {ConnectionKey} failed; the reconcile still runs.")]
    private static partial void WarnCatchUpFailed(ILogger logger, Exception exception, string connectionKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Removing the hook of {ConnectionKey} failed; GitHub drops deliveries the hooks route no longer knows.")]
    private static partial void WarnRemoveHookFailed(ILogger logger, Exception exception, string connectionKey);
}
