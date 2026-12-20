using Microsoft.Extensions.Time.Testing;

namespace DigitalBrain.Testing;

public sealed class TestClock(DateTimeOffset? start = null) : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ClockTimer> _timers = [];
    private readonly FakeTimeProvider _time = new(start ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private long _order;
    private readonly List<TimeSpan> _scheduledDueTimes = [];
    private TaskCompletionSource _timerScheduled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task AdvanceWhenScheduledAsync(TimeSpan? expectedDue = null, TimeSpan? advanceBy = null, CancellationToken ct = default)
    {
        while (true)
        {
            if (TryConsumeScheduled(expectedDue, out var wait, out var due))
            {
                Advance(advanceBy ?? expectedDue ?? due);
                return;
            }
            await wait.WaitAsync(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate) { return _time.GetUtcNow(); }
    }

    public void Advance(TimeSpan by)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);
        DateTimeOffset end;
        lock (_gate) { end = _time.GetUtcNow() + by; }
        while (Step(end)) { }
    }

    public bool Step(DateTimeOffset end)
    {
        ClockTimer? next;
        lock (_gate)
        {
            next = _timers.Where(timer => timer.Due <= end).OrderBy(timer => timer.Due).ThenBy(timer => timer.Order).FirstOrDefault();
            if (next is null)
            {
                if (end > _time.GetUtcNow()) { _time.SetUtcNow(end); }
                return false;
            }
            if (next.Due > _time.GetUtcNow()) { _time.SetUtcNow(next.Due); }
            if (next.Period is { } period) { next.Due += period; }
            else { _timers.Remove(next); }
        }
        next.Fire();
        return true;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new ClockTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    private bool TryConsumeScheduled(TimeSpan? expectedDue, out Task wait, out TimeSpan due)
    {
        lock (_gate)
        {
            var idx = expectedDue is { } target
                ? _scheduledDueTimes.IndexOf(target)
                : (_scheduledDueTimes.Count > 0 ? 0 : -1);
            wait = _timerScheduled.Task;
            if (idx >= 0)
            {
                due = _scheduledDueTimes[idx];
                _scheduledDueTimes.RemoveAt(idx);
                return true;
            }
            due = default;
            return false;
        }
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
                Due = clock._time.GetUtcNow() + (dueTime < TimeSpan.Zero ? TimeSpan.Zero : dueTime);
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
