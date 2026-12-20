using DigitalBrain.Access;
using DigitalBrain.Neurons;

namespace DigitalBrain.Testing;

internal sealed partial class TestNeuronHost
{
    public bool IsKeptAlive(string name)
    {
        lock (_gate) { return _keepAlive.Contains(name); }
    }

    public void StartTimer(string name, TimeSpan due, TimeSpan? period, bool keepAlive = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var timer = os.Clock.CreateTimer(_ => Tick(name, reminder: false), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        lock (_gate)
        {
            if (_timers.Remove(name, out var previous)) { previous.Dispose(); }
            _timers[name] = timer;
            if (keepAlive) { _keepAlive.Add(name); } else { _keepAlive.Remove(name); }
        }
        timer.Change(due, period ?? Timeout.InfiniteTimeSpan);
    }

    public void StopTimer(string name)
    {
        lock (_gate)
        {
            if (_timers.Remove(name, out var timer)) { timer.Dispose(); }
            _keepAlive.Remove(name);
        }
    }

    public void StartReminder(string name, TimeSpan due, TimeSpan period)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(period, TimeSpan.Zero);
        var timer = os.Clock.CreateTimer(_ => Tick(name, reminder: true), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        lock (_gate)
        {
            if (_reminders.Remove(name, out var previous)) { previous.Dispose(); }
            _reminders[name] = timer;
        }
        timer.Change(due, period);
    }

    public void StopReminder(string name)
    {
        lock (_gate)
        {
            if (_reminders.Remove(name, out var timer)) { timer.Dispose(); }
        }
    }

    public IReadOnlyList<string> ReminderNames()
    {
        lock (_gate) { return [.. _reminders.Keys.Order(StringComparer.Ordinal)]; }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var timer in _timers.Values.Concat(_reminders.Values)) { timer.Dispose(); }
            _timers.Clear();
            _reminders.Clear();
        }
        _turns.Dispose();
        _activating.Dispose();
        handle?.Dispose();
        handle = null;
    }

    private void Tick(string name, bool reminder)
    {
        if (!reminder && !IsActive) { return; }
        _ = os.Track(Observe(Turn(interleave: false, async neuron =>
        {
            using var running = TestCallerAmbient.Instance.Enter(Caller.OfScheduler(Id.Brain));
            await NeuronAttachment.Remind(neuron, name, CancellationToken.None).ConfigureAwait(false);
            return 0;
        })));
    }
}
