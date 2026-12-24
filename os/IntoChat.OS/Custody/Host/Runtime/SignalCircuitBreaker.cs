using System.Collections.Concurrent;
using IntoChat.Host.Observability;

namespace IntoChat.Host.Runtime;

public sealed record SignalCircuitDecision(
    bool Allowed,
    string? Reason,
    int HopCount,
    double RemainingTokens);

public sealed class SignalCircuitBreaker
{
    public const int MaxHopCount = 16;
    public const double DefaultSignalsPerSecond = 100.0;
    public const string ScriptCircuitTrippedEvent = "ScriptCircuitTripped";

    private readonly ConcurrentDictionary<string, TokenBucket> _buckets = new(StringComparer.OrdinalIgnoreCase);
    private readonly LocalFlightRecorder? _recorder;
    private readonly TimeProvider _timeProvider;
    private readonly double _ratePerSecond;
    private readonly double _burstCapacity;

    public SignalCircuitBreaker(
        LocalFlightRecorder? recorder = null,
        TimeProvider? timeProvider = null,
        double ratePerSecond = DefaultSignalsPerSecond,
        double burstCapacity = DefaultSignalsPerSecond)
    {
        _recorder = recorder;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _ratePerSecond = Math.Max(1.0, ratePerSecond);
        _burstCapacity = Math.Max(1.0, burstCapacity);
    }

    public SignalCircuitDecision Evaluate(string softwareId, int hopCount, string? causeId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareId);
        if (hopCount > MaxHopCount)
        {
            var reason = $"Causal hop count {hopCount} exceeded MaxHopCount ({MaxHopCount}).";
            RecordTrip(softwareId, reason, causeId);
            return new SignalCircuitDecision(false, reason, hopCount, 0.0);
        }

        var bucket = _buckets.GetOrAdd(softwareId, _ => new TokenBucket(_burstCapacity, _timeProvider.GetUtcNow()));
        if (!bucket.TryConsume(_ratePerSecond, _burstCapacity, _timeProvider.GetUtcNow(), out var remaining))
        {
            var reason = $"Rate limit exceeded ({_ratePerSecond:0.#} signals/sec burst) for '{softwareId}'.";
            RecordTrip(softwareId, reason, causeId);
            return new SignalCircuitDecision(false, reason, hopCount, remaining);
        }

        return new SignalCircuitDecision(true, null, hopCount, remaining);
    }

    public void Reset(string softwareId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareId);
        _buckets.TryRemove(softwareId, out _);
    }

    private void RecordTrip(string softwareId, string reason, string? causeId)
        => _recorder?.Record(ScriptCircuitTrippedEvent, softwareId, reason, Environment.ProcessId, causeId, "circuit");

    private sealed class TokenBucket(double initialTokens, DateTimeOffset initialTimestamp)
    {
        private readonly Lock _gate = new();
        private double _tokens = initialTokens;
        private DateTimeOffset _lastRefill = initialTimestamp;

        public bool TryConsume(double ratePerSecond, double capacity, DateTimeOffset now, out double remaining)
        {
            lock (_gate)
            {
                var elapsedSeconds = Math.Max(0.0, (now - _lastRefill).TotalSeconds);
                if (elapsedSeconds > 0.0)
                {
                    _tokens = Math.Min(capacity, _tokens + (elapsedSeconds * ratePerSecond));
                    _lastRefill = now;
                }

                if (_tokens < 1.0)
                {
                    remaining = _tokens;
                    return false;
                }

                _tokens -= 1.0;
                remaining = _tokens;
                return true;
            }
        }
    }
}
