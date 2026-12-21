using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Topology;

namespace DigitalBrain.Runtime.Orleans.Persistence;

public sealed class PersistedSynapseGraph(
    BrainId brainId,
    IBrainPersistenceStore store,
    OrleansJsonCodec codec,
    TimeProvider? timeProvider = null) : ISynapseGraph, IDisposable
{
    private readonly SemaphoreSlim _persistenceGate = new(1, 1);
    private readonly InMemorySynapseGraph _inner = new();
    private readonly IBrainPersistenceStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly OrleansJsonCodec _codec = codec ?? throw new ArgumentNullException(nameof(codec));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async ValueTask HydrateAsync(CancellationToken ct = default)
    {
        await _persistenceGate.WaitAsync(ct);
        try
        {
            var persisted = await _store.LoadSynapsesAsync(brainId, ct);
            foreach (var record in persisted)
            {
                var synapse = _codec.Deserialize<ISynapse>(record.SynapseUtf8);
                await _inner.SetAsync(synapse, ct);
            }
        }
        finally
        {
            _ = _persistenceGate.Release();
        }
    }

    public void RegisterNeuron(NeuronDescriptor neuron) => _inner.RegisterNeuron(neuron);

    public bool UnregisterNeuron(NeuronId neuronId) => _inner.UnregisterNeuron(neuronId);

    public IReadOnlyList<NeuronDescriptor> GetNeurons() => _inner.GetNeurons();

    public bool TryGetNeuron(NeuronId neuronId, out NeuronDescriptor descriptor)
        => _inner.TryGetNeuron(neuronId, out descriptor);

    public async ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        await _persistenceGate.WaitAsync(ct);
        try
        {
            if (_inner.TryGetSynapse(synapse.Id, out _))
            {
                throw new InvalidOperationException(
                    $"Synapse '{synapse.Id}' is already connected. Use SetSynapseAsync to replace an active synapse atomically.");
            }

            await PersistUpsertCoreAsync(synapse, ct);
            await _inner.ConnectAsync(synapse, ct);
        }
        finally
        {
            _ = _persistenceGate.Release();
        }
    }

    public async ValueTask SetAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        await _persistenceGate.WaitAsync(ct);
        try
        {
            await PersistUpsertCoreAsync(synapse, ct);
            await _inner.SetAsync(synapse, ct);
        }
        finally
        {
            _ = _persistenceGate.Release();
        }
    }

    public async ValueTask<bool> TryTransformSynapseAsync(
        SynapseId synapseId,
        Func<ISynapse, ISynapse> transform,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(transform);
        await _persistenceGate.WaitAsync(ct);
        try
        {
            if (!_inner.TryGetSynapse(synapseId, out var current)) { return false; }
            var updated = transform(current);
            ArgumentNullException.ThrowIfNull(updated);
            if (updated.Id != synapseId)
            {
                throw new InvalidOperationException($"Synapse transform cannot change SynapseId from '{synapseId}' to '{updated.Id}'.");
            }

            if (ReferenceEquals(current, updated) || Equals(current, updated)) { return false; }
            await PersistUpsertCoreAsync(updated, ct);
            return await _inner.TryTransformSynapseAsync(synapseId, _ => updated, ct);
        }
        finally
        {
            _ = _persistenceGate.Release();
        }
    }

    public async ValueTask<bool> DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
    {
        await _persistenceGate.WaitAsync(ct);
        try
        {
            if (!_inner.TryGetSynapse(synapseId, out _)) { return false; }
            _ = await _store.DeleteSynapseAsync(brainId, synapseId, ct);
            return await _inner.DisconnectAsync(synapseId, ct);
        }
        finally
        {
            _ = _persistenceGate.Release();
        }
    }

    public bool TryGetSynapse(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse)
        => _inner.TryGetSynapse(synapseId, out synapse);

    public IReadOnlyList<ISynapse> GetSynapses() => _inner.GetSynapses();

    public IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId)
        => _inner.ResolveOutgoingRoutes(publisherId);

    public void Dispose() => _persistenceGate.Dispose();

    private ValueTask PersistUpsertCoreAsync(ISynapse synapse, CancellationToken ct)
    {
        var utf8 = _codec.Serialize(synapse);
        var record = new PersistedSynapseRecord(synapse.Id, utf8, _timeProvider.GetUtcNow());
        return _store.UpsertSynapseAsync(brainId, record, ct);
    }
}
