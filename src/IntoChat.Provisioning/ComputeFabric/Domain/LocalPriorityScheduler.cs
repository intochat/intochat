namespace IntoChat.ComputeFabric.Domain;

public sealed class LocalPriorityScheduler
{
    private readonly Lock _gate = new();
    private readonly ThermalBatteryGate _thermalGate;
    private readonly PriorityQueue<ComputeLeaseWaiter, (int Priority, long Sequence)> _waiters = new();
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
        List<ComputeLeaseWaiter>? rejectedWaiters = null;

        lock (_gate)
        {
            _ownerVoiceCallActive = active;
            if (active && _activePolicy.PauseDuringOwnerVoiceCall)
            {
                toPreempt = CollectExternalActiveLeasesLocked();
                rejectedWaiters = DequeueExternalWaitersLocked();
            }
        }

        PreemptAll(toPreempt);
        RejectAll(rejectedWaiters);
    }

    public ValueTask<ComputeLeaseHandle> AcquireAsync(ComputePriority priority, long estimatedVramBytes = 0, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = estimatedVramBytes;
        _ = ValidateAdmissionPreconditions(priority);

        List<ComputeLeaseHandle>? preemptedForP0;
        ComputeLeaseWaiter queuedWaiter;
        lock (_gate)
        {
            var id = ++_nextId;
            if (TryAcquireImmediateLocked(id, priority, ct, out var immediate, out preemptedForP0))
            {
                PreemptAll(preemptedForP0);
                return ValueTask.FromResult(immediate!);
            }

            queuedWaiter = new ComputeLeaseWaiter(id, priority, ct);
            _waiters.Enqueue(queuedWaiter, ((int)priority, id));
        }

        PreemptAll(preemptedForP0);
        return new ValueTask<ComputeLeaseHandle>(queuedWaiter.AttachCancellationAsync());
    }

    internal void ReleaseLease(ComputeLeaseHandle lease)
    {
        ComputeLeaseWaiter? promoted;
        ComputeLeaseHandle? promotedHandle;

        lock (_gate)
        {
            if (!_activeLeases.Remove(lease.LeaseId)) { return; }
            if (lease.Priority == ComputePriority.OwnerInteractiveVoice && _activeOwnerP0Count > 0) { _activeOwnerP0Count--; }
            (promoted, promotedHandle) = TryPromoteNextWaiterLocked();
        }

        _ = promoted?.Completion.TrySetResult(promotedHandle!);
    }

    private GpuSharePolicy ValidateAdmissionPreconditions(ComputePriority priority)
    {
        GpuSharePolicy policySnapshot;
        lock (_gate)
        {
            policySnapshot = _activePolicy;
            if (IsExternal(priority) && IsVoiceBlockingExternalLocked())
            {
                throw new ComputePreemptedException("External GPU compute refused while owner interactive voice session is active.");
            }
        }

        if (!_thermalGate.CanAdmit(priority, policySnapshot, out _, out var denialReason))
        {
            throw new ComputePreemptedException(denialReason ?? "Thermal or battery policy refused external compute.");
        }

        return policySnapshot;
    }

    private bool TryAcquireImmediateLocked(
        long id, ComputePriority priority, CancellationToken ct, out ComputeLeaseHandle? immediate, out List<ComputeLeaseHandle>? preemptedForP0)
    {
        preemptedForP0 = null;
        if (priority == ComputePriority.OwnerInteractiveVoice)
        {
            preemptedForP0 = CollectExternalActiveLeasesLocked();
            var nonExternalActive = _activeLeases.Values.Count(static l => !IsExternal(l.Priority));
            if (nonExternalActive < _maxConcurrentGpuSlots)
            {
                immediate = new ComputeLeaseHandle(this, id, priority, ct);
                _activeLeases[id] = immediate;
                _activeOwnerP0Count++;
                return true;
            }
        }
        else if (_activeLeases.Count < _maxConcurrentGpuSlots && _waiters.Count == 0)
        {
            immediate = new ComputeLeaseHandle(this, id, priority, ct);
            _activeLeases[id] = immediate;
            return true;
        }

        immediate = null;
        return false;
    }

    private (ComputeLeaseWaiter? Waiter, ComputeLeaseHandle? Handle) TryPromoteNextWaiterLocked()
    {
        while (_waiters.Count > 0 && _activeLeases.Count < _maxConcurrentGpuSlots)
        {
            var candidate = _waiters.Dequeue();
            if (candidate.CallerToken.IsCancellationRequested) { _ = candidate.Completion.TrySetCanceled(candidate.CallerToken); continue; }
            if (IsExternal(candidate.Priority) && IsVoiceBlockingExternalLocked())
            {
                _ = candidate.Completion.TrySetException(new ComputePreemptedException("Preempted by owner voice session."));
                continue;
            }

            var handle = new ComputeLeaseHandle(this, candidate.Id, candidate.Priority, candidate.CallerToken);
            _activeLeases[candidate.Id] = handle;
            if (candidate.Priority == ComputePriority.OwnerInteractiveVoice) { _activeOwnerP0Count++; }
            return (candidate, handle);
        }

        return (null, null);
    }

    private List<ComputeLeaseHandle>? CollectExternalActiveLeasesLocked()
    {
        List<ComputeLeaseHandle>? list = null;
        foreach (var lease in _activeLeases.Values)
        {
            if (IsExternal(lease.Priority)) { (list ??= []).Add(lease); }
        }

        return list;
    }

    private List<ComputeLeaseWaiter>? DequeueExternalWaitersLocked()
    {
        if (_waiters.Count == 0) { return null; }
        List<ComputeLeaseWaiter>? rejected = null;
        var kept = new List<(ComputeLeaseWaiter W, (int, long) P)>();
        while (_waiters.TryDequeue(out var w, out var p))
        {
            if (IsExternal(w.Priority)) { (rejected ??= []).Add(w); }
            else { kept.Add((w, p)); }
        }

        foreach (var (w, p) in kept) { _waiters.Enqueue(w, p); }
        return rejected;
    }

    private bool IsVoiceBlockingExternalLocked()
        => (_ownerVoiceCallActive || _activeOwnerP0Count > 0) && _activePolicy.PauseDuringOwnerVoiceCall;

    private static bool IsExternal(ComputePriority priority)
        => priority is ComputePriority.PersonalPairCluster or ComputePriority.ExternalMeshGrant;

    private static void PreemptAll(List<ComputeLeaseHandle>? leases)
    {
        if (leases is null) { return; }
        foreach (var lease in leases) { lease.Preempt(); }
    }

    private static void RejectAll(List<ComputeLeaseWaiter>? waiters)
    {
        if (waiters is null) { return; }
        var err = new ComputePreemptedException("External GPU compute paused during active owner Ino voice call.");
        foreach (var w in waiters) { _ = w.Completion.TrySetException(err); }
    }
}
