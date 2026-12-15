using DigitalBrain.Runtime.Http.Webhooks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Hooks;

// One list of connections a refresh walks, and what it asks each of them.
internal sealed record HookWalk<TInbound>(string Key, Func<TInbound, Task> Act, string What) where TInbound : class;

// Keeps every hooked connection of one connector pointed at this kernel's public URL: once after start (each registers again if
// its URL changed, then catches up once on what it missed) and again whenever the URL changes (a quick tunnel restarted). Each
// walk reads one list as the module in the system brain and asks every connection on it, as the module in that connection's
// brain; a failed list or connection never stops the rest. Nothing here polls.
internal partial class ConnectorHooks<TInbound>(
    IServiceProvider plain,
    IPublicIngress ingress,
    IHostApplicationLifetime lifetime,
    HookOwners owners,
    HookWalk<TInbound>[] walks,
    ILogger logger) : BackgroundService where TInbound : class
{
    private readonly SemaphoreSlim _changed = new(0);

    protected IPublicIngress Ingress => ingress;

    protected ILogger Logger => logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(Timeout.Infinite, lifetime.ApplicationStarted).WaitAsync(stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (lifetime.ApplicationStarted.IsCancellationRequested) { }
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
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            ingress.Changed -= OnChanged;
        }
    }

    // What a connector does besides its connections on each pass (GitHub points its App's own webhook here).
    protected virtual Task BeforeWalksAsync(bool first, CancellationToken cancellationToken) => Task.CompletedTask;

    private void OnChanged(Uri? _) => _changed.Release();

    private async Task RefreshAsync(bool first, CancellationToken cancellationToken)
    {
        await BeforeWalksAsync(first, cancellationToken).ConfigureAwait(false);
        foreach (var walk in walks)
        {
            string[] keys;
            try { keys = await owners.ReadAsync(plain, walk.Key).ConfigureAwait(false); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_reading_the_list(logger, error, owners.Module, walk.Key);
                continue;
            }

            foreach (var key in keys)
            {
                try
                {
                    var connection = owners.ConnectionOf(key);
                    using (owners.AsModule(plain, connection.Brain.Value))
                    {
                        if (HookOwners.Neuron<TInbound>(plain, connection) is not { } target)
                        {
                            logger.LogWarning("This host reaches no neurons, so {Connection} on {List} was skipped.", key, walk.Key);
                            continue;
                        }

                        await walk.Act(target).ConfigureAwait(false);
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Warn_walk_What(logger, error);
                }
            }
        }
    }

    public override void Dispose()
    {
        _changed.Dispose();
        base.Dispose();
        GC.SuppressFinalize(this);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading the {Value0} list {Value1}")]
    private static partial void Warn_reading_the_list(ILogger logger, Exception exception, string Value0, string Value1);
    [LoggerMessage(Level = LogLevel.Warning, Message = "walk.What")]
    private static partial void Warn_walk_What(ILogger logger, Exception exception);
}
