using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Webhooks;
using DigitalBrain.Runtime.Orleans.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.GitHub.Webhook;

// Keeps every GitHub hook pointed at this kernel's public URL: once after start (each hooked connection registers again if its
// URL changed, then catches up once on what it missed) and again whenever the URL changes (a quick tunnel restarted). With
// ManageAppWebhook it also points a BYO App's webhook at /hooks/github/app and redelivers what the App missed. Nothing here polls.
internal sealed class GitHubHooks(
    IServiceProvider plain,
    IPublicIngress ingress,
    IHostApplicationLifetime lifetime,
    GitHubAppRegistration registration,
    IGitHubHookApi api,
    IOptions<GitHubModuleOptions> options,
    TimeProvider clock,
    ILogger<GitHubHooks> logger) : BackgroundService
{
    // GitHub keeps deliveries for about three days; older gaps are covered by each connection's one-shot reconcile.
    internal static readonly TimeSpan DeliveryRetention = TimeSpan.FromDays(3);

    private readonly SemaphoreSlim _changed = new(0);
    private Uri? _appHook;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(Timeout.Infinite, lifetime.ApplicationStarted).WaitAsync(stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (lifetime.ApplicationStarted.IsCancellationRequested) { }
        catch (OperationCanceledException) { return; }

        ingress.Changed += OnChanged;
        try
        {
            var started = clock.GetUtcNow();
            var first = true;
            do
            {
                await RefreshAsync(first ? started - DeliveryRetention : null, stoppingToken).ConfigureAwait(false);
                first = false;
                await _changed.WaitAsync(stoppingToken).ConfigureAwait(false);
            }
            while (!stoppingToken.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            ingress.Changed -= OnChanged;
        }
    }

    private void OnChanged(Uri? _) => _changed.Release();

    private async Task RefreshAsync(DateTimeOffset? appSince, CancellationToken ct)
    {
        if (options.Value.ManageAppWebhook) { await RefreshAppHookAsync(appSince, ct).ConfigureAwait(false); }
        var edge = plain.GetRequiredService<EdgeAuthority>();
        string[] keys;
        try
        {
            using (edge.Enter(edge.Module(GitHubModule.ManifestName, new BrainId(IGitHubRepositoryIndex.SystemBrain))))
            {
                keys = await Neuron<IGitHubRepositoryIndex>(IGitHubRepositoryIndex.HooksKey).Read().ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogSwallowed(error, "reading the GitHub hooks index");
            return;
        }

        foreach (var key in keys)
        {
            try
            {
                using (edge.Enter(edge.Module(GitHubModule.ManifestName, new BrainId(key.Split('/')[0]))))
                {
                    await Neuron<IGitHubInbound>(key).RefreshHook(force: false).ConfigureAwait(false);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogSwallowed(error, "refreshing a GitHub connection's hook");
            }
        }
    }

    private async Task RefreshAppHookAsync(DateTimeOffset? since, CancellationToken ct)
    {
        if (ingress.BaseUrl is not { } baseUrl) { return; }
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
                logger.LogInformation("Asked GitHub to redeliver {Count} missed App deliveries.", redelivered);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogSwallowed(error, "pointing the GitHub App's webhook at this kernel");
        }
    }

    private T Neuron<T>(string fullKey) where T : class
        => plain.GetService<INeuronProxies>() is { } proxies
            ? proxies.Get<T>(SiloNeurons.IdOf(typeof(T), fullKey))
            : SiloNeurons.Get<T>(plain, fullKey);

    public override void Dispose()
    {
        _changed.Dispose();
        base.Dispose();
    }
}
