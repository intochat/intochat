using System.Globalization;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Topology;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Topology;

[BrainAffinePlacement]
public sealed class BrainFieldGrain(
    IBrainPersistenceStore store,
    OrleansJsonCodec codec,
    TimeProvider? timeProvider = null) : Grain, IBrainFieldGrain
{
    private readonly IBrainPersistenceStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly OrleansJsonCodec _codec = codec ?? throw new ArgumentNullException(nameof(codec));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly InMemorySynapseGraph _graph = new();
    private BrainId _brainId;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        _brainId = new BrainId(this.GetPrimaryKeyString());
        var persisted = await _store.LoadSynapsesAsync(_brainId, cancellationToken);
        foreach (var row in persisted)
        {
            var synapse = _codec.Deserialize<ISynapse>(row.SynapseUtf8);
            _graph.Set(synapse);
            if (MathF.Abs(row.LearnedDelta) > 1e-6f)
            {
                _ = _graph.ReinforceSynapse(synapse.Id, row.LearnedDelta);
            }
        }

        await base.OnActivateAsync(cancellationToken);
    }

    public async Task UpsertSynapseAsync(OrleansUtf8Payload synapsePayload)
    {
        var synapse = _codec.Decode<ISynapse>(synapsePayload);
        _graph.Set(synapse);
        var learnedDelta = GetLearnedDelta(synapse.Id);
        var record = new PersistedSynapseRecord(
            synapse.Id,
            synapse.PackId,
            synapsePayload.Utf8Json,
            learnedDelta,
            _timeProvider.GetUtcNow());
        await _store.UpsertSynapseAsync(_brainId, record);
    }

    public async Task<bool> DeleteSynapseAsync(string synapseId)
    {
        var id = SynapseId.Parse(synapseId, CultureInfo.InvariantCulture);
        var removedGraph = _graph.Disconnect(id);
        var removedStore = await _store.DeleteSynapseAsync(_brainId, id);
        return removedGraph || removedStore;
    }

    public async Task<int> DeletePackSynapsesAsync(string packId)
    {
        var id = PackId.Parse(packId, CultureInfo.InvariantCulture);
        var removedGraph = _graph.DisconnectPack(id);
        var removedStore = await _store.DeletePackSynapsesAsync(_brainId, id);
        return Math.Max(removedGraph, removedStore);
    }

    public Task<OrleansUtf8Payload> LoadSynapsesAsync()
    {
        var synapses = _graph.GetSynapses();
        var array = synapses as ISynapse[] ?? [.. synapses];
        return Task.FromResult(_codec.Encode(array));
    }

    public async Task<bool> ReinforceSynapseAsync(string synapseId, float deltaStep, float rowExcitatoryBudget)
    {
        var id = SynapseId.Parse(synapseId, CultureInfo.InvariantCulture);
        if (!_graph.ReinforceSynapse(id, deltaStep, rowExcitatoryBudget))
        {
            return false;
        }

        if (_graph.TryGetSynapse(id, out var synapse))
        {
            var record = new PersistedSynapseRecord(
                id,
                synapse.PackId,
                _codec.Serialize(synapse),
                GetLearnedDelta(id),
                _timeProvider.GetUtcNow());
            await _store.UpsertSynapseAsync(_brainId, record);
        }

        return true;
    }

    private float GetLearnedDelta(SynapseId id)
        => _graph.GetLearnedDeltas().TryGetValue(id, out var delta) ? delta : 0f;
}
