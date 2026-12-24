using System.Diagnostics;
using System.Threading.Channels;
using IntoChat.Signals.Watch;

namespace IntoChat.Kernel.Mcp.Tools;

internal static class ReactiveWaitCore
{
    private const int MinTimeoutSeconds = 1;
    private const int MaxTimeoutSeconds = 1_800;

    internal static async Task<TResult> AwaitSignalStreamAsync<TSignal, TResult>(
        object watchTarget, ISignalWatch watch, int timeoutSeconds, Func<TSignal, bool> filter,
        Func<CancellationToken, Task<TResult?>> prepareAfterSubscribeAsync, Func<CancellationToken, Task<TResult?>> tryInspectSettledAsync,
        Func<long, CancellationToken, Task<TResult>> buildTimeoutAsync, Func<long, CancellationToken, Task<TResult>> buildClosedAsync,
        Action<Exception> logWatchWarning, CancellationToken ct)
        where TSignal : Signal where TResult : class
    {
        var sw = Stopwatch.StartNew();
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds)));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var events = CreateChannel<TSignal>();
        var subscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pump = StartSignalPump(watchTarget, watch, events, subscribed, filter, logWatchWarning, linkedCts.Token);
        try
        {
            var settled = await WaitForSettledAsync(events, subscribed, prepareAfterSubscribeAsync, tryInspectSettledAsync, linkedCts.Token).ConfigureAwait(false);
            sw.Stop();
            return settled ?? await buildClosedAsync(sw.ElapsedMilliseconds, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            sw.Stop();
            return await buildTimeoutAsync(sw.ElapsedMilliseconds, ct).ConfigureAwait(false);
        }
        finally { await StopSignalPumpAsync(linkedCts, pump).ConfigureAwait(false); }
    }

    private static async Task<TResult?> WaitForSettledAsync<TSignal, TResult>(
        Channel<TSignal?> events, TaskCompletionSource subscribed,
        Func<CancellationToken, Task<TResult?>> prepareAfterSubscribeAsync,
        Func<CancellationToken, Task<TResult?>> tryInspectSettledAsync, CancellationToken waitCt)
        where TSignal : Signal where TResult : class
    {
        await subscribed.Task.WaitAsync(waitCt).ConfigureAwait(false);
        if (await prepareAfterSubscribeAsync(waitCt).ConfigureAwait(false) is { } early)
        {
            return early;
        }

        events.Writer.TryWrite(null);
        await foreach (var _ in events.Reader.ReadAllAsync(waitCt).ConfigureAwait(false))
        {
            if (await tryInspectSettledAsync(waitCt).ConfigureAwait(false) is { } settled)
            {
                return settled;
            }
        }

        return null;
    }

    private static Channel<TSignal?> CreateChannel<TSignal>()
        where TSignal : Signal
        => Channel.CreateBounded<TSignal?>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

    private static Task StartSignalPump<TSignal>(
        object watchTarget, ISignalWatch watch, Channel<TSignal?> events, TaskCompletionSource subscribed,
        Func<TSignal, bool> filter, Action<Exception> logWatchWarning, CancellationToken waitCt)
        where TSignal : Signal
        => Task.Run(() => PumpSignalsAsync(watchTarget, watch, events, subscribed, filter, logWatchWarning, waitCt), CancellationToken.None);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Forwards pump failure to TaskCompletionSource and ChannelWriter consumers.")]
    private static async Task PumpSignalsAsync<TSignal>(
        object watchTarget, ISignalWatch watch, Channel<TSignal?> events, TaskCompletionSource subscribed,
        Func<TSignal, bool> filter, Action<Exception> logWatchWarning, CancellationToken waitCt)
        where TSignal : Signal
    {
        try
        {
            await foreach (var sig in watch.On<TSignal>(watchTarget, () => { _ = subscribed.TrySetResult(); return Task.CompletedTask; }, waitCt).ConfigureAwait(false))
            {
                if (filter(sig)) { _ = events.Writer.TryWrite(sig); }
            }
        }
        catch (OperationCanceledException) when (waitCt.IsCancellationRequested) { _ = subscribed.TrySetCanceled(waitCt); }
        catch (Exception ex) { logWatchWarning(ex); _ = subscribed.TrySetException(ex); _ = events.Writer.TryComplete(ex); }
    }

    private static async Task StopSignalPumpAsync(CancellationTokenSource linkedCts, Task pump)
    {
        await linkedCts.CancelAsync().ConfigureAwait(false);
        try
        {
            await pump.ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            _ = ex;
        }
    }
}
