namespace IntoChat.ComputeFabric.Domain;

public sealed class ComputePreemptedException(string message) : OperationCanceledException(message);

public sealed class ComputeLeaseHandle : IDisposable
{
    private readonly LocalPriorityScheduler _scheduler;
    private readonly CancellationTokenSource _leaseCts;
    private int _disposed;

    internal ComputeLeaseHandle(
        LocalPriorityScheduler scheduler,
        long leaseId,
        ComputePriority priority,
        CancellationToken callerToken)
    {
        _scheduler = scheduler;
        LeaseId = leaseId;
        Priority = priority;
        _leaseCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
    }

    public long LeaseId { get; }

    public ComputePriority Priority { get; }

    public CancellationToken ExecutionToken => _leaseCts.Token;

    public bool WasPreemptedByOwner { get; private set; }

    internal void Preempt()
    {
        WasPreemptedByOwner = true;
        try { _leaseCts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _scheduler.ReleaseLease(this);
        _leaseCts.Dispose();
    }
}

/// <summary>
/// Deterministic 4-tier local GPU priority scheduler:
/// <c>P0 (OwnerInteractiveVoice) &gt; P1 (OwnerBackground) &gt; P2 (PersonalPairCluster) &gt; P3 (ExternalMeshGrant)</c>.
/// <list type="bullet">
/// <item>Owner <c>P0</c> interactive/voice turns preempt any in-flight <c>P2</c>/<c>P3</c> external leases immediately via linked <see cref="CancellationTokenSource"/>.</item>
/// <item>Calling <see cref="NotifyOwnerVoiceCallActive"/>(<see langword="true"/>) blocks new <c>P2</c>/<c>P3</c> admission and cancels in-flight external leases in &lt;5ms.</item>
/// </list>
/// </summary>
public sealed class LocalPriorityScheduler
{
    private readonly Lock _gate = new();
    private readonly ThermalBatteryGate _thermalGate;
    private readonly PriorityQueue<Waiter, (int Priority, long Sequence)> _waiters = new();
    private readonly Dictionary<long, ComputeLeaseHandle> _activeLeases = [];
    private readonly int _maxConcurrentGpuSlots;
    private GpuSharePolicy _activePolicy = new(AllowPersonalPairCluster: true, AllowMeshFriendLending: false);
    private bool _ownerVoiceCallActive;
    private long _nextId;
    private int _activeOwnerP0Count;

    public LocalPriorityScheduler(ThermalBatteryGate? thermalGate = null, int maxConcurrentGpuSlots = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrentGpuSlots, 1);
        _thermalGate = thermalGate ?? new ThermalBatteryGate();
        _maxConcurrentGpuSlots = maxConcurrentGpuSlots;
    }

    public bool IsOwnerVoiceCallActive
    {
        get
        {
            lock (_gate)
            {
                return _ownerVoiceCallActive || _activeOwnerP0Count > 0;
            }
        }
    }

    public GpuSharePolicy ActivePolicy
    {
        get
        {
            lock (_gate) { return _activePolicy; }
        }
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_gate) { _activePolicy = value; }
        }
    }

    public void NotifyOwnerVoiceCallActive(bool active)
    {
        List<ComputeLeaseHandle>? toPreempt = null;
        List<Waiter>? rejectedWaiters = null;

        lock (_gate)
        {
            _ownerVoiceCallActive = active;
            if (active && _activePolicy.PauseDuringOwnerVoiceCall)
            {
                foreach (var lease in _activeLeases.Values)
                {
                    if (lease.Priority is ComputePriority.PersonalPairCluster or ComputePriority.ExternalMeshGrant)
                    {
                        (toPreempt ??= []).Add(lease);
                    }
                }

                if (_waiters.Count > 0)
                {
                    var kept = new List<(Waiter W, (int, long) P)>();
                    while (_waiters.TryDequeue(out var w, out var p))
                    {
                        if (w.Priority is ComputePriority.PersonalPairCluster or ComputePriority.ExternalMeshGrant)
                        {
                            (rejectedWaiters ??= []).Add(w);
                        }
                        else
                        {
                            kept.Add((w, p));
                        }
                    }

                    foreach (var (w, p) in kept)
                    {
                        _waiters.Enqueue(w, p);
                    }
                }
            }
        }

        if (toPreempt is not null)
        {
            foreach (var lease in toPreempt)
            {
                lease.Preempt();
            }
        }

        if (rejectedWaiters is not null)
        {
            var err = new ComputePreemptedException("External GPU compute paused during active owner Ino voice call.");
            foreach (var w in rejectedWaiters)
            {
                w.Completion.TrySetException(err);
            }
        }
    }

    public ValueTask<ComputeLeaseHandle> AcquireAsync(
        ComputePriority priority,
        long estimatedVramBytes = 0,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = estimatedVramBytes;

        GpuSharePolicy policySnapshot;
        lock (_gate)
        {
            policySnapshot = _activePolicy;
            if (priority is ComputePriority.PersonalPairCluster or ComputePriority.ExternalMeshGrant
                && (_ownerVoiceCallActive || _activeOwnerP0Count > 0)
                && policySnapshot.PauseDuringOwnerVoiceCall)
            {
                throw new ComputePreemptedException("External GPU compute refused while owner interactive voice session is active.");
            }
        }

        if (!_thermalGate.CanAdmit(priority, policySnapshot, out _, out var denialReason))
        {
            throw new ComputePreemptedException(denialReason ?? "Thermal or battery policy refused external compute.");
        }

        List<ComputeLeaseHandle>? preemptedForP0 = null;
        Waiter? queuedWaiter = null;

        lock (_gate)
        {
            var id = ++_nextId;

            // Owner P0 immediately preempts in-flight P2/P3 leases and bypasses saturated external slots!
            if (priority == ComputePriority.OwnerInteractiveVoice)
            {
                foreach (var active in _activeLeases.Values)
                {
                    if (active.Priority is ComputePriority.PersonalPairCluster or ComputePriority.ExternalMeshGrant)
                    {
                        (preemptedForP0 ??= []).Add(active);
                    }
                }

                var nonExternalActive = _activeLeases.Values.Count(static l => l.Priority is ComputePriority.OwnerInteractiveVoice or ComputePriority.OwnerBackground);
                if (nonExternalActive < _maxConcurrentGpuSlots)
                {
                    var immediate = new ComputeLeaseHandle(this, id, priority, ct);
                    _activeLeases[id] = immediate;
                    _activeOwnerP0Count++;
                    if (preemptedForP0 is not null)
                    {
                        foreach (var p in preemptedForP0) { p.Preempt(); }
                    }

                    return ValueTask.FromResult(immediate);
                }
            }
            else if (_activeLeases.Count < _maxConcurrentGpuSlots && _waiters.Count == 0)
            {
                var immediate = new ComputeLeaseHandle(this, id, priority, ct);
                _activeLeases[id] = immediate;
                return ValueTask.FromResult(immediate);
            }

            queuedWaiter = new Waiter(id, priority, ct);
            _waiters.Enqueue(queuedWaiter, ((int)priority, id));
        }

        if (preemptedForP0 is not null)
        {
            foreach (var p in preemptedForP0) { p.Preempt(); }
        }

        return new ValueTask<ComputeLeaseHandle>(queuedWaiter.AttachCancellationAsync());
    }

    internal void ReleaseLease(ComputeLeaseHandle lease)
    {
        Waiter? promoted = null;
        ComputeLeaseHandle? promotedHandle = null;

        lock (_gate)
        {
            if (!_activeLeases.Remove(lease.LeaseId))
            {
                return;
            }

            if (lease.Priority == ComputePriority.OwnerInteractiveVoice && _activeOwnerP0Count > 0)
            {
                _activeOwnerP0Count--;
            }

            while (_waiters.Count > 0 && _activeLeases.Count < _maxConcurrentGpuSlots)
            {
                var candidate = _waiters.Dequeue();
                if (candidate.CallerToken.IsCancellationRequested)
                {
                    candidate.Completion.TrySetCanceled(candidate.CallerToken);
                    continue;
                }

                if (candidate.Priority is ComputePriority.PersonalPairCluster or ComputePriority.ExternalMeshGrant
                    && (_ownerVoiceCallActive || _activeOwnerP0Count > 0)
                    && _activePolicy.PauseDuringOwnerVoiceCall)
                {
                    candidate.Completion.TrySetException(new ComputePreemptedException("Preempted by owner voice session."));
                    continue;
                }

                promotedHandle = new ComputeLeaseHandle(this, candidate.Id, candidate.Priority, candidate.CallerToken);
                _activeLeases[candidate.Id] = promotedHandle;
                if (candidate.Priority == ComputePriority.OwnerInteractiveVoice)
                {
                    _activeOwnerP0Count++;
                }

                promoted = candidate;
                break;
            }
        }

        promoted?.Completion.TrySetResult(promotedHandle!);
    }

    private sealed class Waiter(long id, ComputePriority priority, CancellationToken callerToken)
    {
        public long Id { get; } = id;
        public ComputePriority Priority { get; } = priority;
        public CancellationToken CallerToken { get; } = callerToken;
        public TaskCompletionSource<ComputeLeaseHandle> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ComputeLeaseHandle> AttachCancellationAsync()
        {
            await using var reg = CallerToken.Register(static state =>
            {
                var w = (Waiter)state!;
                w.Completion.TrySetCanceled(w.CallerToken);
            }, this);
            return await Completion.Task.ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Tracks active owner live voice call leases with automatic 30-second heartbeat TTL expiry
/// (<c>CLAUDE.md</c> observer lease rule) so an abrupt client disconnect or WebSocket drop
/// never leaves external NVIDIA PAIR / Mesh GPU lending permanently paused.
/// </summary>
public sealed class VoiceCallPreemptionObserver
{
    public static readonly TimeSpan DefaultLeaseTtl = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly LocalPriorityScheduler _scheduler;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _leaseTtl;
    private readonly Dictionary<string, DateTimeOffset> _activeCallExpiries = new(StringComparer.Ordinal);

    public VoiceCallPreemptionObserver(
        LocalPriorityScheduler scheduler,
        TimeProvider? clock = null,
        TimeSpan? leaseTtl = null)
    {
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _clock = clock ?? TimeProvider.System;
        _leaseTtl = leaseTtl is { } ttl && ttl > TimeSpan.Zero ? ttl : DefaultLeaseTtl;
    }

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
            _activeCallExpiries.Remove(sessionId);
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
                _activeCallExpiries.Remove(id);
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
