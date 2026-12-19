using DigitalBrain.Neurons;
using Microsoft.Extensions.Time.Testing;

namespace DigitalBrain.Testing;

public sealed class ManualTime(DateTimeOffset? start = null)
    : FakeTimeProvider(start ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

public sealed class ManualTimers : ITimers
{
    private readonly ManualTime _time;
    private readonly Dictionary<string, (DateTimeOffset Due, TimeSpan? Period)> _timers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _keepAlive = new(StringComparer.Ordinal);

    public ManualTimers(ManualTime time) => _time = time ?? throw new ArgumentNullException(nameof(time));

    public Func<string, Task>? OnFire { get; set; }

    public IReadOnlyCollection<string> Names => _timers.Keys;

    public IReadOnlyCollection<string> KeepAliveNames => _keepAlive;

    public void Start(string name, TimeSpan due, TimeSpan? period) => Start(name, due, period, keepAlive: false);

    public void Start(string name, TimeSpan due, TimeSpan? period, bool keepAlive)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _timers[name] = (_time.GetUtcNow() + due, period);
        if (keepAlive) { _keepAlive.Add(name); } else { _keepAlive.Remove(name); }
    }

    public void Stop(string name)
    {
        _timers.Remove(name);
        _keepAlive.Remove(name);
    }

    public async Task<IReadOnlyList<string>> Advance(TimeSpan by)
    {
        var end = _time.GetUtcNow() + by;
        var fired = new List<string>();
        while (true)
        {
            var next = _timers.Where(timer => timer.Value.Due <= end).OrderBy(timer => timer.Value.Due).ThenBy(timer => timer.Key, StringComparer.Ordinal).FirstOrDefault();
            if (next.Key is null) { break; }
            _time.Advance(next.Value.Due - _time.GetUtcNow() is var step && step > TimeSpan.Zero ? step : TimeSpan.Zero);
            if (next.Value.Period is { } period && period > TimeSpan.Zero) { _timers[next.Key] = (next.Value.Due + period, period); }
            else { _timers.Remove(next.Key); _keepAlive.Remove(next.Key); }
            fired.Add(next.Key);
            if (OnFire is not null) { await OnFire(next.Key).ConfigureAwait(false); }
        }
        _time.Advance(end - _time.GetUtcNow());
        return fired;
    }
}

public sealed class ManualReminders : IReminders
{
    private readonly Dictionary<string, (TimeSpan Due, TimeSpan Period)> _reminders = new(StringComparer.Ordinal);

    public Neuron? Target { get; set; }

    public Task Start(string name, TimeSpan due, TimeSpan period)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _reminders[name] = (due, period);
        return Task.CompletedTask;
    }

    public Task Stop(string name)
    {
        _reminders.Remove(name);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> Names() => Task.FromResult<IReadOnlyList<string>>([.. _reminders.Keys.Order(StringComparer.Ordinal)]);

    public Task Fire(string name, CancellationToken cancellationToken = default)
        => Target is { } neuron
            ? NeuronAttachment.Remind(neuron, name, cancellationToken)
            : throw new InvalidOperationException("No neuron is attached.");
}
