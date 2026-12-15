using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Modules.Hooks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

// Keeps every hooked GitHub connection pointed at this kernel's public URL through the shared hooks kit. With ManageAppWebhook
// it also points a BYO App's webhook at /hooks/github/app on each pass, and on the first asks GitHub to redeliver what the App
// missed. Nothing here polls.
internal sealed partial class GitHubHooks(
    IServiceProvider plain,
    IPublicIngress ingress,
    IHostApplicationLifetime lifetime,
    GitHubAppRegistration registration,
    IGitHubHookApi api,
    IOptions<GitHubModuleOptions> options,
    TimeProvider clock,
    ILogger<GitHubHooks> logger)
    : ConnectorHooks<IGitHubInbound>(plain, ingress, lifetime, GitHubHookKeys.Owners,
        [new(IGitHubRepositoryIndex.HooksKey, static target => target.RefreshHook(force: false), "refreshing a GitHub connection's hook")], logger)
{
    // GitHub keeps deliveries for about three days; older gaps are covered by each connection's one-shot reconcile.
    internal static readonly TimeSpan DeliveryRetention = TimeSpan.FromDays(3);

    private Uri? _appHook;

    protected override Task BeforeWalksAsync(bool first, CancellationToken cancellationToken)
        => options.Value.ManageAppWebhook ? RefreshAppHookAsync(first ? clock.GetUtcNow() - DeliveryRetention : null, cancellationToken) : Task.CompletedTask;

    private async Task RefreshAppHookAsync(DateTimeOffset? since, CancellationToken ct)
    {
        if (Ingress.BaseUrl is not { } baseUrl) { return; }
        var url = WebhookRoutes.UrlFor(baseUrl, GitHubModule.ManifestName, GitHubHookReceiver.AppHook);
        try
        {
            if (await registration.ReadAppIdAsync(ct).ConfigureAwait(false) is null) { return; }
            var jwt = GitHubInstallationTokens.CreateAppJwt(await registration.ReleaseAsync(ct).ConfigureAwait(false), clock.GetUtcNow());
            if (url != _appHook)
            {
                await api.SetAppHookAsync(jwt, url, ct).ConfigureAwait(false);
                _appHook = url;
            }

            if (since is { } from)
            {
                var redelivered = await api.RedeliverAppHookAsync(jwt, from, ct).ConfigureAwait(false);
                Logger.LogInformation("Asked GitHub to redeliver {Count} missed App deliveries.", redelivered);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_pointing_the_GitHub_App_s_webhook_at(Logger, error);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "pointing the GitHub App's webhook at this kernel")]
    private static partial void Warn_pointing_the_GitHub_App_s_webhook_at(ILogger logger, Exception exception);
}
