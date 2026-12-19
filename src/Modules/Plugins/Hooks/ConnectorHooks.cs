using DigitalBrain.Runtime.Http.Webhooks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Hooks;

internal sealed record HookWalk<TInbound>(string Key, Func<TInbound, Task> Act, string What) where TInbound : class;

internal sealed partial class ConnectorHooks<TInbound>(
    IServiceProvider plain,
    IPublicIngress ingress,
    IHostApplicationLifetime lifetime,
    HookOwners owners,
    HookWalk<TInbound>[] walks,
    ILogger logger,
    Func<bool, CancellationToken, Task>? beforeWalks = null) : BackgroundService where TInbound : class
{
    private readonly SemaphoreSlim _changed = new(0);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, lifetime.ApplicationStarted).WaitAsync(stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (lifetime.ApplicationStarted.IsCancellationRequested) { DebugStartupWaitCompleted(logger); }
        catch (OperationCanceledException) { return; }

        ingress.Changed += OnChanged;
        try
        {
            var first = true;
            do
            {
                await RefreshAsync(first, stoppingToken).ConfigureAwait(false);
                first = false;
                await _changed.WaitAsync(stoppingToken).ConfigureAwait(false);
            }
            while (!stoppingToken.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { DebugRefreshLoopStopped(logger); }
        finally
        {
            ingress.Changed -= OnChanged;
        }
    }

    public override void Dispose()
    {
        _changed.Dispose();
        base.Dispose();
    }

    private void OnChanged(Uri? _) => _changed.Release();

    private async Task RefreshAsync(bool first, CancellationToken cancellationToken)
    {
        if (beforeWalks is not null) { await beforeWalks(first, cancellationToken).ConfigureAwait(false); }
        foreach (var walk in walks)
        {
            var keys = await TryReadWalkKeysAsync(walk).ConfigureAwait(false);
            if (keys is null) { continue; }
            await WalkConnectionsAsync(walk, keys).ConfigureAwait(false);
        }
    }

    private async Task<string[]?> TryReadWalkKeysAsync(HookWalk<TInbound> walk)
    {
        try { return await owners.ReadAsync(plain, walk.Key).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnReadingList(logger, error, owners.Module, walk.Key);
            return null;
        }
    }

    private async Task WalkConnectionsAsync(HookWalk<TInbound> walk, string[] keys)
    {
        foreach (var key in keys)
        {
            try
            {
                var connection = owners.ConnectionOf(key);
                using (owners.AsModule(plain, connection.Brain.Value))
                {
                    if (HookOwners.Neuron<TInbound>(plain, connection) is not { } target)
                    {
                        WarnConnectionSkipped(logger, key, walk.Key);
                        continue;
                    }
                    await walk.Act(target).ConfigureAwait(false);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                WarnWebhookWalkFailed(logger, error, walk.What);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Application startup completed before connector hook delay elapsed.")]
    private static partial void DebugStartupWaitCompleted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Connector hook refresh loop stopped on shutdown.")]
    private static partial void DebugRefreshLoopStopped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read connection list from {Module}/{ListKey}.")]
    private static partial void WarnReadingList(ILogger logger, Exception exception, string module, string listKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "This host reaches no neurons, so {Connection} on {ListKey} was skipped.")]
    private static partial void WarnConnectionSkipped(ILogger logger, string connection, string listKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook walk failed: {WalkDescription}")]
    private static partial void WarnWebhookWalkFailed(ILogger logger, Exception exception, string walkDescription);
}
