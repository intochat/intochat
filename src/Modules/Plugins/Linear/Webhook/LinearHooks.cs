using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Webhooks;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Host.Webhooks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Linear.Webhook;

// POST /hooks/linear/{hook}: the opaque hook names one workspace connection, which checks Linear-Signature against its own
// secret. Linear deliveries always come straight from Linear; nothing forwards them.
internal sealed class LinearHookReceiver(IServiceProvider plain) : IWebhookReceiver
{
    internal static readonly ActivitySource Source = new("IntoChat.OS.Modules.Linear");

    public string Connector => LinearModule.ManifestName;

    public async Task<WebhookOutcome> ReceiveAsync(WebhookDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        if (delivery.Header(WebhookScheme.Linear.DeliveryIdHeader) is not { Length: > 0 } deliveryId) { return WebhookOutcome.BadRequest; }
        var owners = await LinearHookIndex.UseAsync(plain, ILinearHookIndex.HookKey(delivery.Hook), static index => index.Read()).ConfigureAwait(false) ?? [];
        if (owners.Length != 1) { return WebhookOutcome.Unknown; }
        var brain = owners[0].Split('/')[0];
        var edge = plain.GetRequiredService<EdgeAuthority>();
        using var asModule = edge.Enter(edge.Module(LinearModule.ManifestName, new BrainId(brain)));
        using var activity = Source.StartActivity("linear.webhook.accept", ActivityKind.Consumer);
        activity?.SetTag("linear.delivery", deliveryId);
        try
        {
            var target = Neuron<ILinearInbound>(new NeuronId(new BrainId(brain), LinearModule.ManifestName, owners[0][(brain.Length + 1)..]));
            var outcome = await target.AcceptHook(new LinearHookDelivery(delivery.Hook, deliveryId, delivery.Body, delivery.Header(WebhookScheme.Linear.SignatureHeader)), cancellationToken).ConfigureAwait(false);
            activity?.SetTag("linear.outcome", outcome.ToString());
            return outcome;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            (plain.GetService<ILoggerFactory>()?.CreateLogger<LinearHookReceiver>() ?? OsConsoleLog.For<LinearHookReceiver>())
                .LogSwallowed(error, "delivering a Linear webhook to its connection");
            activity?.SetStatus(ActivityStatusCode.Error);
            return WebhookOutcome.Unavailable;
        }
    }

    private T Neuron<T>(NeuronId id) where T : class
        => plain.GetService<INeuronProxies>() is { } proxies ? proxies.Get<T>(id) : SiloNeurons.Get<T>(plain, id);
}

// Keeps every Linear workspace's webhook pointed at this kernel's public URL: once after start (each registers again if its URL
// changed, then catches up once) and whenever the URL changes. Nothing here polls.
internal sealed class LinearHooks(IServiceProvider plain, IPublicIngress ingress, IHostApplicationLifetime lifetime, ILogger<LinearHooks> logger) : BackgroundService
{
    private readonly SemaphoreSlim _changed = new(0);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(Timeout.Infinite, lifetime.ApplicationStarted).WaitAsync(stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (lifetime.ApplicationStarted.IsCancellationRequested) { }
        catch (OperationCanceledException) { return; }

        ingress.Changed += OnChanged;
        try
        {
            do
            {
                await RefreshAsync().ConfigureAwait(false);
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

    private async Task RefreshAsync()
    {
        string[] keys;
        try { keys = await LinearHookIndex.UseAsync(plain, ILinearHookIndex.HooksKey, static index => index.Read()).ConfigureAwait(false) ?? []; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogSwallowed(error, "reading the Linear hooks index");
            return;
        }

        await EachAsync(keys, static target => target.RefreshHook(force: false), "refreshing a Linear connection's hook").ConfigureAwait(false);

        // Disconnected workspaces whose grant Linear has not confirmed revoked yet: each tries again.
        string[] revokes;
        try { revokes = await LinearHookIndex.UseAsync(plain, ILinearHookIndex.RevokesKey, static index => index.Read()).ConfigureAwait(false) ?? []; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogSwallowed(error, "reading the pending Linear revocations");
            return;
        }

        await EachAsync(revokes, static target => target.RetryRevoke(), "revoking a disconnected Linear workspace's grant").ConfigureAwait(false);
    }

    private async Task EachAsync(string[] keys, Func<ILinearInbound, Task> act, string what)
    {
        var edge = plain.GetRequiredService<EdgeAuthority>();
        foreach (var key in keys)
        {
            var brain = key.Split('/')[0];
            try
            {
                using (edge.Enter(edge.Module(LinearModule.ManifestName, new BrainId(brain))))
                {
                    var id = new NeuronId(new BrainId(brain), LinearModule.ManifestName, key[(brain.Length + 1)..]);
                    var target = plain.GetService<INeuronProxies>() is { } proxies ? proxies.Get<ILinearInbound>(id) : SiloNeurons.Get<ILinearInbound>(plain, id);
                    await act(target).ConfigureAwait(false);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogSwallowed(error, what);
            }
        }
    }

    public override void Dispose()
    {
        _changed.Dispose();
        base.Dispose();
    }
}
