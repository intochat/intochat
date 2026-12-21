using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using DigitalBrain.Configuration;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Neurons;

public interface INeuronRuntime : IAsyncDisposable
{
    long TopologyVersion { get; }

    ValueTask MountAsync(INeuron neuron, CancellationToken ct = default);

    ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default);

    IReadOnlyList<NeuronDescriptor> GetNeurons();

    bool TryGetDescriptor(NeuronId id, out NeuronDescriptor descriptor);

    IAsyncEnumerable<Signal> DispatchTurnAsync(
        NeuronId targetId,
        SignalEnvelope stimulus,
        CancellationToken ct = default);
}

public sealed class InMemoryNeuronRuntime : INeuronRuntime
{
    private readonly ConcurrentDictionary<NeuronId, HostedNeuronSlot> _slots = new();
    private readonly ActivationThreshold _defaultThreshold;
    private long _version;

    public InMemoryNeuronRuntime(IOptions<BrainOptions>? options = null)
    {
        var validated = BrainDomainOptionsValidator.FreezeOrThrow(options?.Value ?? new BrainOptions());
        _defaultThreshold = validated.DefaultActivationThreshold;
    }

    public long TopologyVersion => Volatile.Read(ref _version);

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        var nextSlot = new HostedNeuronSlot(neuron, _defaultThreshold);
        if (_slots.TryRemove(neuron.Id, out var previousSlot))
        {
            _ = Interlocked.Increment(ref _version);
            await previousSlot.DeactivateAndDisposeAsync(ct);
        }

        _slots[neuron.Id] = nextSlot;
        await nextSlot.ActivateAsync(ct);
        _ = Interlocked.Increment(ref _version);
    }

    public async ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        if (!_slots.TryRemove(id, out var removedSlot))
        {
            return false;
        }

        _ = Interlocked.Increment(ref _version);
        await removedSlot.DeactivateAndDisposeAsync(ct);
        return true;
    }

    public IReadOnlyList<NeuronDescriptor> GetNeurons()
        => [.. _slots.Values.Select(static s => s.Descriptor)];

    public bool TryGetDescriptor(NeuronId id, out NeuronDescriptor descriptor)
    {
        if (_slots.TryGetValue(id, out var slot))
        {
            descriptor = slot.Descriptor;
            return true;
        }

        descriptor = default;
        return false;
    }

    public async IAsyncEnumerable<Signal> DispatchTurnAsync(
        NeuronId targetId,
        SignalEnvelope stimulus,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (!_slots.TryGetValue(targetId, out var slot))
        {
            yield break;
        }

        await foreach (var emitted in slot.ExecuteSerializedTurnAsync(stimulus, ct))
        {
            yield return emitted;
        }
    }

    public async ValueTask DisposeAsync()
    {
        var keys = _slots.Keys.ToArray();
        foreach (var key in keys)
        {
            if (_slots.TryRemove(key, out var slot))
            {
                await slot.DeactivateAndDisposeAsync(CancellationToken.None);
            }
        }
    }

    private sealed class HostedNeuronSlot(INeuron neuron, ActivationThreshold defaultThreshold) : IDisposable
    {
        private readonly SemaphoreSlim _mailboxGate = new(1, 1);

        public NeuronDescriptor Descriptor { get; } = NeuronDescriptor.FromNeuron(neuron, defaultThreshold);

        public async ValueTask ActivateAsync(CancellationToken ct)
        {
            await _mailboxGate.WaitAsync(ct);
            try
            {
                await neuron.OnActivatedAsync(ct);
            }
            finally
            {
                _ = _mailboxGate.Release();
            }
        }

        public async IAsyncEnumerable<Signal> ExecuteSerializedTurnAsync(
            SignalEnvelope stimulus,
            [EnumeratorCancellation] CancellationToken ct)
        {
            await _mailboxGate.WaitAsync(ct);
            try
            {
                await foreach (var signal in neuron.ReactAsync(stimulus, ct))
                {
                    yield return signal;
                }
            }
            finally
            {
                _ = _mailboxGate.Release();
            }
        }

        public async ValueTask DeactivateAndDisposeAsync(CancellationToken ct)
        {
            await _mailboxGate.WaitAsync(ct);
            try
            {
                await neuron.OnDeactivatedAsync(ct);
            }
            finally
            {
                _ = _mailboxGate.Release();
                Dispose();
            }
        }

        public void Dispose() => _mailboxGate.Dispose();
    }
}
