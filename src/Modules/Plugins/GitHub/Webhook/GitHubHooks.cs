using DigitalBrain.Runtime.Http.Webhooks;
using IntoChat.OS.Modules.Hooks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

internal sealed partial class GitHubHooks(
    IServiceProvider plain,
    IPublicIngress ingress,
    IHostApplicationLifetime lifetime,
    GitHubAppRegistration registration,
    IGitHubHookApi api,
    IOptions<GitHubModuleOptions> options,
    TimeProvider clock,
    ILogger<GitHubHooks> logger) : IHostedService, IDisposable
{
    internal static readonly TimeSpan DeliveryRetention = TimeSpan.FromDays(3);

    private readonly ConnectorHooks<IGitHubInbound> _runner = new(
        plain,
        ingress,
        lifetime,
        GitHubHookKeys.Owners,
        [new(IGitHubRepositoryIndex.HooksKey, static target => target.RefreshHook(force: false), "refreshing a GitHub connection's hook")],
        logger,
        (first, ct) => options.Value.ManageAppWebhook
            ? RefreshAppHookAsync(ingress, registration, api, clock, logger, first ? clock.GetUtcNow() - DeliveryRetention : null, ct)
            : Task.CompletedTask);

    private static Uri? _appHook;

    public Task StartAsync(CancellationToken cancellationToken) => _runner.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => _runner.StopAsync(cancellationToken);

    public void Dispose() => _runner.Dispose();

    private static async Task RefreshAppHookAsync(
        IPublicIngress ingress, GitHubAppRegistration registration, IGitHubHookApi api, TimeProvider clock, ILogger logger, DateTimeOffset? since, CancellationToken ct)
    {
        if (ingress.BaseUrl is not { } baseUrl) { return; }
        var url = WebhookRoutes.UrlFor(baseUrl, GitHubModule.ManifestName, GitHubHookReceiver.AppHook);
        try
        {
            if (await registration.ReadAppIdAsync(ct).ConfigureAwait(false) is null) { return; }
            var jwt = GitHubInstallationTokens.CreateAppJwt(await registration.ReleaseAsync(ct).ConfigureAwait(false), clock.GetUtcNow());
            if (url != _appHook) { await api.SetAppHookAsync(jwt, url, ct).ConfigureAwait(false); _appHook = url; }
            if (since is { } from) { InfoAppDeliveriesRedelivered(logger, await api.RedeliverAppHookAsync(jwt, from, ct).ConfigureAwait(false)); }
        }
        catch (Exception error) when (error is not OperationCanceledException) { WarnAppHookRefreshFailed(logger, error); }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Asked GitHub to redeliver {Count} missed App deliveries.")]
    private static partial void InfoAppDeliveriesRedelivered(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed pointing the GitHub App's webhook at this kernel.")]
    private static partial void WarnAppHookRefreshFailed(ILogger logger, Exception exception);
}
