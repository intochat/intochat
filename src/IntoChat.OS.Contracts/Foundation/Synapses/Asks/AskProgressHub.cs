using System.Collections.Concurrent;

namespace DigitalBrain;

public interface IAskProgress
{
    ValueTask ReportProgress(string runId, string status, double? fraction = null, CancellationToken ct = default);
    IDisposable Subscribe(Action<AskProgressed> follower, string? unit = null, string? runId = null);
}

public sealed class AskProgressHub : IAskProgress
{
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<long, Subscription> _followers = new();
    private readonly ConcurrentDictionary<string, ActiveRun> _runs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ThrottleEntry> _throttles = new(StringComparer.Ordinal);
    private long _nextFollowerId;

    public AskProgressHub(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public async ValueTask ReportProgress(string runId, string status, double? fraction = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentNullException.ThrowIfNull(status);
        ct.ThrowIfCancellationRequested();
        var clamped = AskRun.ClampFraction(fraction);
        if (_runs.TryGetValue(runId, out var active))
        {
            await active.OnReport(status, clamped, ct).ConfigureAwait(false);
            return;
        }
        Dispatch(new AskProgressed(string.Empty, runId, runId, status, clamped));
    }

    public IDisposable Subscribe(Action<AskProgressed> follower, string? unit = null, string? runId = null)
    {
        ArgumentNullException.ThrowIfNull(follower);
        var id = Interlocked.Increment(ref _nextFollowerId);
        var sub = new Subscription(this, id, follower, unit, runId);
        _followers[id] = sub;
        return sub;
    }

    internal IDisposable RegisterRun(string runId, string unit, string key, Func<string, double?, CancellationToken, ValueTask> onReport)
    {
        var active = new ActiveRun(runId, unit, key, onReport);
        _runs[runId] = active;
        var aliasKey = $"{unit}/{key}";
        _ = _runs.TryAdd(aliasKey, active);
        _ = _runs.TryAdd(key, active);
        return new RunRegistration(this, runId, aliasKey, key, active);
    }

    internal bool Dispatch(AskProgressed progress)
    {
        var now = _time.GetUtcNow();
        var throttleKey = string.IsNullOrEmpty(progress.Unit) ? progress.RunId : $"{progress.Unit}|{progress.RunId}";
        if (_throttles.TryGetValue(throttleKey, out var last)
            && progress.Fraction != 1.0
            && string.Equals(last.Status, progress.Status, StringComparison.Ordinal)
            && Nullable.Equals(last.Fraction, progress.Fraction)
            && now - last.At < AskLimits.ProgressThrottle)
        {
            return false;
        }
        _throttles[throttleKey] = new ThrottleEntry(progress.Status, progress.Fraction, now);
        foreach (var pair in _followers)
        {
            if (pair.Value.Matches(progress)) { pair.Value.Follower(progress); }
        }
        return true;
    }

    private void RemoveFollower(long id) => _ = _followers.TryRemove(id, out _);

    private void UnregisterRun(string runId, string aliasKey, string key, ActiveRun active)
    {
        _ = _runs.TryRemove(new KeyValuePair<string, ActiveRun>(runId, active));
        _ = _runs.TryRemove(new KeyValuePair<string, ActiveRun>(aliasKey, active));
        _ = _runs.TryRemove(new KeyValuePair<string, ActiveRun>(key, active));
        var throttleKey = string.IsNullOrEmpty(active.Unit) ? runId : $"{active.Unit}|{runId}";
        _ = _throttles.TryRemove(throttleKey, out _);
    }

    private readonly record struct ThrottleEntry(string Status, double? Fraction, DateTimeOffset At);
    private sealed record ActiveRun(string RunId, string Unit, string Key, Func<string, double?, CancellationToken, ValueTask> OnReport);

    private sealed class Subscription(AskProgressHub hub, long id, Action<AskProgressed> follower, string? unit, string? runId) : IDisposable
    {
        private int _disposed;
        public Action<AskProgressed> Follower => follower;

        public bool Matches(AskProgressed progress) =>
            (unit is null || string.Equals(unit, progress.Unit, StringComparison.Ordinal))
            && (runId is null || string.Equals(runId, progress.RunId, StringComparison.Ordinal) || string.Equals(runId, progress.Key, StringComparison.Ordinal));

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) { hub.RemoveFollower(id); }
        }
    }

    private sealed class RunRegistration(AskProgressHub hub, string runId, string aliasKey, string key, ActiveRun active) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) { hub.UnregisterRun(runId, aliasKey, key, active); }
        }
    }
}
