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

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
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
