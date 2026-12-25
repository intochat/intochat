using System.Diagnostics;

namespace IntoChat.Signals.Watch;

public interface ISignalWatch
{
    IAsyncEnumerable<T> On<T>(object neuron, CancellationToken cancellationToken = default) where T : DigitalBrain.Signal
        => On<T>(neuron, static () => Task.CompletedTask, cancellationToken);

    IAsyncEnumerable<T> On<T>(object neuron, Func<Task> onSubscribed, CancellationToken cancellationToken = default) where T : DigitalBrain.Signal;
}

public readonly record struct SignalWatchOutcome<TSignal>(
    bool Received,
    bool TimedOut,
    long ElapsedMs,
    TSignal? Signal = null)
    where TSignal : DigitalBrain.Signal;

public static class SignalWatchExtensions
{
    private static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(30);

    public static async Task<SignalWatchOutcome<TSignal>> WaitFirstAsync<TSignal>(
        this ISignalWatch watch,
        object neuron,
        TimeSpan timeout,
        Func<TSignal, bool>? predicate = null,
        Func<Task>? onSubscribed = null,
        CancellationToken cancellationToken = default)
        where TSignal : DigitalBrain.Signal
    {
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(neuron);

        var clamped = timeout < MinTimeout ? MinTimeout : timeout > MaxTimeout ? MaxTimeout : timeout;
        var sw = Stopwatch.StartNew();
        using var timeoutCts = new CancellationTokenSource(clamped);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            var subscribed = onSubscribed ?? (static () => Task.CompletedTask);
            await foreach (var signal in watch.On<TSignal>(neuron, subscribed, linkedCts.Token).ConfigureAwait(false))
            {
                if (predicate is null || predicate(signal))
                {
                    sw.Stop();
                    return new SignalWatchOutcome<TSignal>(true, false, sw.ElapsedMilliseconds, signal);
                }
            }

            sw.Stop();
            return new SignalWatchOutcome<TSignal>(false, false, sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            return new SignalWatchOutcome<TSignal>(false, true, sw.ElapsedMilliseconds);
        }
    }
}
