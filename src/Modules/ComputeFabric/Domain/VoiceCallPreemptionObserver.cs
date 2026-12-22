namespace IntoChat.ComputeFabric.Domain;

public sealed class VoiceCallPreemptionObserver(
    LocalPriorityScheduler scheduler,
    TimeProvider? clock = null,
    TimeSpan? leaseTtl = null)
{
    public static readonly TimeSpan DefaultLeaseTtl = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly LocalPriorityScheduler _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly TimeSpan _leaseTtl = leaseTtl is { } ttl && ttl > TimeSpan.Zero ? ttl : DefaultLeaseTtl;
    private readonly Dictionary<string, DateTimeOffset> _activeCallExpiries = new(StringComparer.Ordinal);

    public IDisposable BeginOrRenewCallSession(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        RenewLease(sessionId);
        return new SessionScope(this, sessionId);
    }

    public void RenewLease(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        var now = _clock.GetUtcNow();
        bool anyActive;
        lock (_gate)
        {
            PruneExpiredLocked(now);
            _activeCallExpiries[sessionId] = now + _leaseTtl;
            anyActive = _activeCallExpiries.Count > 0;
        }

        _scheduler.NotifyOwnerVoiceCallActive(anyActive);
    }

    public void EndCallSession(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return;
        }

        var now = _clock.GetUtcNow();
        bool anyActive;
        lock (_gate)
        {
            _ = _activeCallExpiries.Remove(sessionId);
            PruneExpiredLocked(now);
            anyActive = _activeCallExpiries.Count > 0;
        }

        _scheduler.NotifyOwnerVoiceCallActive(anyActive);
    }

    public bool EvaluateExpiredLeases()
    {
        var now = _clock.GetUtcNow();
        bool anyActive;
        lock (_gate)
        {
            PruneExpiredLocked(now);
            anyActive = _activeCallExpiries.Count > 0;
        }

        _scheduler.NotifyOwnerVoiceCallActive(anyActive);
        return anyActive;
    }

    private void PruneExpiredLocked(DateTimeOffset now)
    {
        if (_activeCallExpiries.Count == 0)
        {
            return;
        }

        List<string>? expired = null;
        foreach (var (id, exp) in _activeCallExpiries)
        {
            if (now >= exp)
            {
                (expired ??= []).Add(id);
            }
        }

        if (expired is not null)
        {
            foreach (var id in expired)
            {
                _ = _activeCallExpiries.Remove(id);
            }
        }
    }

    private sealed class SessionScope(VoiceCallPreemptionObserver owner, string sessionId) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.EndCallSession(sessionId);
            }
        }
    }
}
