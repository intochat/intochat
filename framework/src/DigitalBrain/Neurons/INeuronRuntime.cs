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
    private readonly ConcurrentDictionary<NeuronId, SemaphoreSlim> _lifecycleGates = new();
    private readonly ConcurrentDictionary<NeuronId, HostedNeuronSlot> _slots = new();

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        var lifecycleGate = _lifecycleGates.GetOrAdd(neuron.Id, static _ => new SemaphoreSlim(1, 1));
        await lifecycleGate.WaitAsync(ct);
        try
        {
            if (_slots.TryRemove(neuron.Id, out var previousSlot))
            {
                await previousSlot.DeactivateAndReleaseAsync(ct);
            }

            var nextSlot = new HostedNeuronSlot(neuron);
            try
            {
                await nextSlot.ActivateAsync(ct);
                _slots[neuron.Id] = nextSlot;
            }
            catch
            {
                nextSlot.Dispose();
                throw;
            }
        }
        finally
        {
            _ = lifecycleGate.Release();
        }
    }

    public async ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        var lifecycleGate = _lifecycleGates.GetOrAdd(id, static _ => new SemaphoreSlim(1, 1));
        await lifecycleGate.WaitAsync(ct);
        try
        {
            if (!_slots.TryRemove(id, out var removedSlot))
            {
                return false;
            }

            await removedSlot.DeactivateAndReleaseAsync(ct);
            return true;
        }
        finally
        {
            _ = lifecycleGate.Release();
        }
    }

    public async IAsyncEnumerable<Signal> DispatchAsync(
        NeuronId targetId,
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!_slots.TryGetValue(targetId, out var slot) || !slot.TryAcquireReference())
        {
            yield break;
        }

        try
        {
            await foreach (var emitted in slot.ExecuteSerializedTurnAsync(stimuli, ct))
            {
                yield return emitted;
            }
        }
        finally
        {
            slot.ReleaseReference();
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var key in _slots.Keys.ToArray())
        {
            _ = await UnmountAsync(key, CancellationToken.None);
        }

        foreach (var key in _lifecycleGates.Keys.ToArray())
        {
            if (_lifecycleGates.TryRemove(key, out var gate))
            {
                gate.Dispose();
            }
        }
    }

    private sealed class HostedNeuronSlot(INeuron neuron) : IDisposable
    {
        private readonly Lock _referenceLock = new();
        private readonly SemaphoreSlim _mailboxGate = new(1, 1);
        private int _activeReferences = 1;
        private bool _closing;
        private bool _deactivated;

        public bool TryAcquireReference()
        {
            lock (_referenceLock)
            {
                if (_closing || _activeReferences == 0) { return false; }
                _activeReferences++;
                return true;
            }
        }

        public void ReleaseReference()
        {
            var shouldDispose = false;
            lock (_referenceLock)
            {
                _activeReferences--;
                if (_activeReferences == 0) { shouldDispose = true; }
            }

            if (shouldDispose) { Dispose(); }
        }

        public async ValueTask ActivateAsync(CancellationToken ct)
        {
            await _mailboxGate.WaitAsync(ct);
            try { await neuron.OnActivatedAsync(ct); }
            finally { _ = _mailboxGate.Release(); }
        }

        public async IAsyncEnumerable<Signal> ExecuteSerializedTurnAsync(
            IReadOnlyList<SignalEnvelope> stimuli,
            [EnumeratorCancellation] CancellationToken ct)
        {
            await _mailboxGate.WaitAsync(ct);
            try
            {
                if (_deactivated) { yield break; }
                await foreach (var signal in neuron.ReactAsync(stimuli, ct))
                {
                    yield return signal;
                }
            }
            finally { _ = _mailboxGate.Release(); }
        }

        public async ValueTask DeactivateAndReleaseAsync(CancellationToken ct)
        {
            lock (_referenceLock) { _closing = true; }
            await _mailboxGate.WaitAsync(ct);
            try
            {
                if (!_deactivated)
                {
                    _deactivated = true;
                    await neuron.OnDeactivatedAsync(ct);
                }
            }
            finally
            {
                _ = _mailboxGate.Release();
                ReleaseReference();
            }
        }

        public void Dispose() => _mailboxGate.Dispose();
    }
}
