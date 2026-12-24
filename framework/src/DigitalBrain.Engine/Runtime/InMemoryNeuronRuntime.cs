using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Engine;

public sealed class InMemoryNeuronRuntime : INeuronRuntime
{
    private readonly ConcurrentDictionary<NeuronId, MountedSlot> _slots = new();

    public bool TryGetMountedNeuron(NeuronId id, [NotNullWhen(true)] out ILocalNeuron? neuron)
    {
        if (_slots.TryGetValue(id, out var slot))
        {
            neuron = slot.Neuron;
            return true;
        }

        neuron = null;
        return false;
    }

    public async ValueTask MountAsync(ILocalNeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        if (neuron.Id.IsEmpty) { throw new ArgumentException("Neuron must have a valid NeuronId.", nameof(neuron)); }

        var slot = new MountedSlot(neuron);
        if (!_slots.TryAdd(neuron.Id, slot))
        {
            throw new InvalidOperationException($"Neuron '{neuron.Id}' is already mounted.");
        }

        try
        {
            await neuron.OnActivatedAsync(ct);
        }
        catch
        {
            _ = _slots.TryRemove(neuron.Id, out _);
            slot.Dispose();
            throw;
        }
    }

    public async ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        if (!_slots.TryRemove(id, out var slot)) { return false; }
        using (await slot.AcquireAsync(ct))
        {
            await slot.Neuron.OnDeactivatedAsync(ct);
        }

        slot.Dispose();
        return true;
    }

    public async ValueTask<IReadOnlyList<Signal>> ExecuteAsync(
        NeuronId id,
        ReadOnlyMemory<Signal> signals,
        CancellationToken ct = default)
    {
        if (!_slots.TryGetValue(id, out var slot)) { return []; }

        using (await slot.AcquireAsync(ct))
        {
            List<Signal>? emitted = null;
            await foreach (var output in slot.Neuron.ProcessAsync(signals, ct))
            {
                if (output is null) { continue; }
                emitted ??= [];
                emitted.Add(output);
            }

            return emitted is null ? Array.Empty<Signal>() : emitted;
        }
    }

    public async ValueTask DisposeAsync()
    {
        var ids = _slots.Keys.ToArray();
        for (var i = 0; i < ids.Length; i++)
        {
            _ = await UnmountAsync(ids[i]);
        }
    }

    private sealed class MountedSlot(ILocalNeuron neuron) : IDisposable
    {
        private readonly SemaphoreSlim _gate = new(1, 1);

        public ILocalNeuron Neuron { get; } = neuron;

        public ValueTask<TurnLease> AcquireAsync(CancellationToken ct)
            => _gate.Wait(0, CancellationToken.None) ? ValueTask.FromResult(new TurnLease(_gate)) : AcquireSlowAsync(ct);

        private async ValueTask<TurnLease> AcquireSlowAsync(CancellationToken ct)
        {
            await _gate.WaitAsync(ct);
            return new TurnLease(_gate);
        }

        public void Dispose() => _gate.Dispose();
    }

    private readonly struct TurnLease(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
