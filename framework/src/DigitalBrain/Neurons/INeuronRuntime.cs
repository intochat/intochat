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
    private readonly ConcurrentDictionary<NeuronId, HostedNeuronSlot> _slots = new();

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        var nextSlot = new HostedNeuronSlot(neuron);
        if (_slots.TryRemove(neuron.Id, out var previousSlot))
        {
            await previousSlot.DeactivateAndDisposeAsync(ct);
        }

        _slots[neuron.Id] = nextSlot;
        await nextSlot.ActivateAsync(ct);
    }

    public async ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        if (!_slots.TryRemove(id, out var removedSlot))
        {
            return false;
        }

        await removedSlot.DeactivateAndDisposeAsync(ct);
        return true;
    }

    public async IAsyncEnumerable<Signal> DispatchAsync(
        NeuronId targetId,
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!_slots.TryGetValue(targetId, out var slot))
        {
            yield break;
        }

        await foreach (var emitted in slot.ExecuteSerializedTurnAsync(stimuli, ct))
        {
            yield return emitted;
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var key in _slots.Keys.ToArray())
        {
            if (_slots.TryRemove(key, out var slot))
            {
                await slot.DeactivateAndDisposeAsync(CancellationToken.None);
            }
        }
    }

    private sealed class HostedNeuronSlot(INeuron neuron) : IDisposable
    {
        private readonly SemaphoreSlim _mailboxGate = new(1, 1);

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
                await foreach (var signal in neuron.ReactAsync(stimuli, ct))
                {
                    yield return signal;
                }
            }
            finally { _ = _mailboxGate.Release(); }
        }

        public async ValueTask DeactivateAndDisposeAsync(CancellationToken ct)
        {
            await _mailboxGate.WaitAsync(ct);
            try { await neuron.OnDeactivatedAsync(ct); }
            finally
            {
                _ = _mailboxGate.Release();
                Dispose();
            }
        }

        public void Dispose() => _mailboxGate.Dispose();
    }
}
