using System.Globalization;
using DigitalBrain.Plasticity;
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
        }

        await base.OnActivateAsync(cancellationToken);
    }

    public async Task UpsertSynapseAsync(OrleansUtf8Payload synapsePayload)
    {
        var synapse = _codec.Decode<ISynapse>(synapsePayload);
        _graph.Set(synapse);
        var record = new PersistedSynapseRecord(synapse.Id, synapsePayload.Utf8Json, _timeProvider.GetUtcNow());
        await _store.UpsertSynapseAsync(_brainId, record);
    }

    public async Task<bool> DeleteSynapseAsync(string synapseId)
    {
        var id = SynapseId.Parse(synapseId, CultureInfo.InvariantCulture);
        var removedGraph = _graph.Disconnect(id);
        var removedStore = await _store.DeleteSynapseAsync(_brainId, id);
        return removedGraph || removedStore;
    }

    public Task<OrleansUtf8Payload> LoadSynapsesAsync()
    {
        var synapses = _graph.GetSynapses();
        var array = synapses as ISynapse[] ?? [.. synapses];
        return Task.FromResult(_codec.Encode(array));
    }

    public async Task<bool> ReinforceSynapseAsync(string synapseId, float outcomeValence, float eligibility, float learningRate)
    {
        var id = SynapseId.Parse(synapseId, CultureInfo.InvariantCulture);
        var outcome = new OutcomeValence(outcomeValence);
        var updated = _graph.TryTransformSynapse(
            id,
            current => current is IPlasticSynapse plastic ? plastic.Reinforce(outcome, eligibility, learningRate) : current);
        if (!updated) { return false; }

        if (_graph.TryGetSynapse(id, out var synapse))
        {
            var record = new PersistedSynapseRecord(id, _codec.Serialize(synapse), _timeProvider.GetUtcNow());
            await _store.UpsertSynapseAsync(_brainId, record);
        }

        return true;
    }
}
