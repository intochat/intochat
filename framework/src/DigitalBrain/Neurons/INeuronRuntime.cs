using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace DigitalBrain.Neurons;

public interface INeuronRuntime : IAsyncDisposable
{
    ValueTask MountAsync(INeuron neuron, CancellationToken ct = default);

    ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default);

    IAsyncEnumerable<Signal> DispatchAsync(
        NeuronId targetId,
        IReadOnlyList<SignalEnvelope> stimuli,
        CancellationToken ct = default);
}

public sealed class InMemoryNeuronRuntime : INeuronRuntime
{
    private readonly ConcurrentDictionary<NeuronId, NeuronSlot> _slots = new();
    private readonly Lock _lifecycleLock = new();
    private readonly Dictionary<NeuronId, LifecycleGate> _lifecycleGates = [];

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        using var lease = await AcquireLifecycleAsync(neuron.Id, ct);
        if (_slots.TryRemove(neuron.Id, out var previous))
        {
            await previous.DeactivateAsync(ct);
        }

        var nextSlot = new NeuronSlot(neuron);
        await nextSlot.ActivateAsync(ct);
        _slots[neuron.Id] = nextSlot;
    }

    public async ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        using var lease = await AcquireLifecycleAsync(id, ct);
        if (!_slots.TryRemove(id, out var slot)) { return false; }
        await slot.DeactivateAsync(ct);
        return true;
    }

    public async IAsyncEnumerable<Signal> DispatchAsync(
        NeuronId targetId,
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!_slots.TryGetValue(targetId, out var slot)) { yield break; }
        await foreach (var signal in slot.RunTurnAsync(stimuli, ct)) { yield return signal; }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var id in _slots.Keys.ToArray())
        {
            _ = await UnmountAsync(id, CancellationToken.None);
        }
    }

    private async ValueTask<LifecycleLease> AcquireLifecycleAsync(NeuronId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        LifecycleGate gate;
        lock (_lifecycleLock)
        {
            if (!_lifecycleGates.TryGetValue(id, out gate!))
            {
                gate = new LifecycleGate();
                _lifecycleGates.Add(id, gate);
            }

            gate.Users++;
        }

        try
        {
            await gate.Semaphore.WaitAsync(ct);
            return new LifecycleLease(this, id, gate);
        }
        catch
        {
            ReleaseLifecycle(id, gate, releaseSemaphore: false);
            throw;
        }
    }

    private void ReleaseLifecycle(NeuronId id, LifecycleGate gate, bool releaseSemaphore)
    {
        if (releaseSemaphore) { _ = gate.Semaphore.Release(); }
        lock (_lifecycleLock)
        {
            gate.Users--;
            if (gate.Users == 0)
            {
                _ = _lifecycleGates.Remove(id);
                gate.Semaphore.Dispose();
            }
        }
    }

    private sealed class LifecycleGate
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int Users { get; set; }
    }

    private readonly struct LifecycleLease(InMemoryNeuronRuntime owner, NeuronId id, LifecycleGate gate) : IDisposable
    {
        public void Dispose() => owner.ReleaseLifecycle(id, gate, releaseSemaphore: true);
    }

    private sealed class NeuronSlot(INeuron neuron)
    {
        private readonly Lock _gateLock = new();
        private Task _tail = Task.CompletedTask;
        private bool _active;

        public async ValueTask ActivateAsync(CancellationToken ct)
        {
            using var lease = await AcquireAsync(ct);
            await neuron.OnActivatedAsync(ct);
            _active = true;
        }

        public async IAsyncEnumerable<Signal> RunTurnAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct)
        {
            using var lease = await AcquireAsync(ct);
            if (!_active) { yield break; }
            await foreach (var signal in neuron.ReactAsync(stimuli, ct)) { yield return signal; }
        }

        public async ValueTask DeactivateAsync(CancellationToken ct)
        {
            using var lease = await AcquireAsync(ct);
            if (!_active) { return; }
            _active = false;
            await neuron.OnDeactivatedAsync(ct);
        }

        private async ValueTask<TurnLease> AcquireAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task previous;
            lock (_gateLock)
            {
                previous = _tail;
                _tail = release.Task;
            }

            try
            {
                await previous.WaitAsync(ct);
                return new TurnLease(release);
            }
            catch
            {
                _ = release.TrySetResult();
                throw;
            }
        }

        private readonly struct TurnLease(TaskCompletionSource release) : IDisposable
        {
            public void Dispose() => _ = release.TrySetResult();
        }
    }
}
