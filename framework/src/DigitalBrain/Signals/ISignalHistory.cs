namespace DigitalBrain.Kernel;

public interface ISignalHistory
{
    Task<SignalPage> Read(NeuronId publisher, long since, int limit, CancellationToken ct);

    Task<SignalPage> Read(long since, int limit, CancellationToken ct);

    Task<SignalPage> ReadTrace(string traceId, long since, int limit, CancellationToken ct);

    IAsyncEnumerable<JournaledSignal> Watch(long since, CancellationToken ct) => SignalTail.Poll(Read, since, SignalTail.PollInterval, SignalTail.MaxPollInterval, ct);
}

internal static class SignalTail
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

    public static readonly TimeSpan MaxPollInterval = TimeSpan.FromSeconds(1);

    public static async IAsyncEnumerable<JournaledSignal> Poll(Func<long, int, CancellationToken, Task<SignalPage>> read, long since, TimeSpan interval,
        TimeSpan maxInterval, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct, Func<Task>? appended = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        var cursor = Math.Max(0, since);
        var wait = interval;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var wake = appended?.Invoke();
            var page = await read(cursor, SignalPage.MaxLimit, ct).ConfigureAwait(false);
            var moved = false;
            foreach (var item in page.Signals) { if (item.Sequence <= cursor) { continue; } cursor = item.Sequence; moved = true; yield return item; }
            if (moved) { wait = interval; continue; }
            var sleep = (delay ?? Task.Delay)(wait, ct);
            wait = TimeSpan.FromTicks(Math.Min(wait.Ticks * 2, maxInterval.Ticks));
            if (wake is null) { await sleep.ConfigureAwait(false); continue; }
            await Task.WhenAny(sleep, wake).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
    }
}
