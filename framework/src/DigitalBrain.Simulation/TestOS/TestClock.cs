using DigitalBrain.Neurons;

namespace DigitalBrain.Testing;

/// <summary>
/// The TestOS clock: time moves only through <see cref="Advance(TimeSpan)"/>, which fires due timers in order. Neuron timers,
/// reminders and call timeouts all run on it; their ticks are queued as turns, so await <see cref="TestOS.Idle"/> after advancing.
/// </summary>
public sealed class TestClock : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ClockTimer> _timers = [];
    private DateTimeOffset _now;
    private long _order;

    private readonly List<TimeSpan> _scheduledDueTimes = [];
    private TaskCompletionSource _timerScheduled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Starts at <paramref name="start"/>, or 2026-01-01 UTC.</summary>
    public TestClock(DateTimeOffset? start = null) => _now = start ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Waits deterministically until a timer with <paramref name="expectedDue"/> (or any positive timer when <paramref name="expectedDue"/> is null)
    /// is registered on this clock, then optionally advances the clock by <paramref name="advanceBy"/> (defaults to the registered due time).
    /// </summary>
    public async Task AdvanceWhenScheduledAsync(TimeSpan? expectedDue = null, TimeSpan? advanceBy = null, CancellationToken ct = default)
    {
        while (true)
        {
            Task wait;
            TimeSpan? matched = null;
            lock (_gate)
            {
                var idx = expectedDue is { } target
                    ? _scheduledDueTimes.IndexOf(target)
                    : (_scheduledDueTimes.Count > 0 ? 0 : -1);
                if (idx >= 0)
                {
                    matched = _scheduledDueTimes[idx];
                    _scheduledDueTimes.RemoveAt(idx);
                }
                wait = _timerScheduled.Task;
            }

            if (matched is { } due)
            {
                Advance(advanceBy ?? expectedDue ?? due);
                return;
            }

            await wait.WaitAsync(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate) { return _now; }
    }

    /// <summary>Moves the clock forward by <paramref name="by"/>, firing every timer that falls due, in due order.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="by"/> is negative.</exception>
    public void Advance(TimeSpan by)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);
        DateTimeOffset end;
        lock (_gate) { end = _now + by; }
        while (Step(end)) { }
    }

    /// <summary>
    /// Moves the clock to the next timer due at or before <paramref name="end"/> and fires it, or advances to <paramref name="end"/>
    /// when no timer is due. Returns <see langword="true"/> if a timer fired.
    /// </summary>
    public bool Step(DateTimeOffset end)
    {
        ClockTimer? next;
        lock (_gate)
        {
            next = _timers.Where(timer => timer.Due <= end).OrderBy(timer => timer.Due).ThenBy(timer => timer.Order).FirstOrDefault();
            if (next is null)
            {
                if (end > _now) { _now = end; }
                return false;
            }
            if (next.Due > _now) { _now = next.Due; }
            if (next.Period is { } period) { next.Due += period; }
            else { _timers.Remove(next); }
        }
        next.Fire();
        return true;
    }

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new ClockTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class ClockTimer(TestClock clock, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset Due { get; set; }

        public TimeSpan? Period { get; private set; }

        public long Order { get; private set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._gate)
            {
                clock._timers.Remove(this);
                if (dueTime == Timeout.InfiniteTimeSpan) { return true; }
                Due = clock._now + (dueTime < TimeSpan.Zero ? TimeSpan.Zero : dueTime);
                Period = period == Timeout.InfiniteTimeSpan || period <= TimeSpan.Zero ? null : period;
                Order = ++clock._order;
                clock._timers.Add(this);
                if (dueTime > TimeSpan.Zero)
                {
                    clock._scheduledDueTimes.Add(dueTime);
                    var signal = clock._timerScheduled;
                    clock._timerScheduled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    signal.TrySetResult();
                }
            }
            return true;
        }

        public void Dispose()
        {
            lock (clock._gate) { clock._timers.Remove(this); }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
