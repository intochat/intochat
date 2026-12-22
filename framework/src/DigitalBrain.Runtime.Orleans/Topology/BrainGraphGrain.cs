using System.Globalization;
using DigitalBrain.Engine;
using DigitalBrain.Engine.Physics;
using DigitalBrain.Engine.Runtime;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Runtime.Orleans.Topology;

[Alias("DigitalBrain.Runtime.Orleans.Topology.IBrainGraphGrain")]
internal interface IBrainGraphGrain : IGrainWithStringKey
{
    [Alias("RegisterNeuronAsync")]
    Task RegisterNeuronAsync(string neuronId, float? thresholdOverride);

    [Alias("UnregisterNeuronAsync")]
    Task<bool> UnregisterNeuronAsync(string neuronId);

    [Alias("ConnectAsync")]
    Task ConnectAsync(OrleansTypedPayload synapse);

    [Alias("DisconnectAsync")]
    Task<bool> DisconnectAsync(string synapseId);

    [Alias("GetSynapsesAsync")]
    Task<OrleansTypedPayload[]> GetSynapsesAsync();

    [Alias("SendAsync")]
    Task<string> SendAsync(OrleansTypedPayload signal);

    [Alias("AskAsync")]
    Task<OrleansWireImpulse> AskAsync(OrleansTypedPayload request, string expectedReplyType);

    [Alias("PropagateAsync")]
    Task<OrleansWireImpulse[]> PropagateAsync(OrleansTypedPayload signal);

    [Alias("LearnAsync")]
    Task LearnAsync(string causeId, float valence);

    [Alias("DeactivateNowAsync")]
    Task DeactivateNowAsync();
}

[BrainAffinePlacement]
internal sealed class BrainGraphGrain(
    IBrainPersistenceStore store,
    OrleansJsonCodec codec,
    INeuronRuntime neuronRuntime,
    ISignalStream signalStream,
    IBrainEngine? brainEngine = null,
    IOptions<BrainOptions>? defaultOptions = null) : Grain, IBrainGraphGrain, IAsyncDisposable
{
    private Brain _brain = null!;
    private BrainId _brainId;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        _brainId = BrainId.Parse(this.GetPrimaryKeyString(), CultureInfo.InvariantCulture);
        var options = defaultOptions?.Value ?? new BrainOptions();
        _brain = new Brain(
            _brainId,
            options,
            brainEngine ?? new ResonanceEngine(options),
            neuronRuntime,
            signalStream,
            ownsInfrastructure: false);

        var neurons = await store.LoadNeuronsAsync(_brainId, cancellationToken);
        foreach (var neuron in neurons)
        {
            _brain.State.RegisterNeuron(neuron.Id, neuron.ThresholdOverride);
        }

        var synapses = await store.LoadSynapsesAsync(_brainId, cancellationToken);
        foreach (var record in synapses)
        {
            var decoded = codec.DecodeSynapse(new OrleansTypedPayload(record.TypeName, record.SynapseUtf8));
            _brain.State.UpsertSynapse(decoded);
        }

        await base.OnActivateAsync(cancellationToken);
    }

    public async Task RegisterNeuronAsync(string neuronId, float? thresholdOverride)
    {
        var id = ParseOwnedNeuronId(neuronId);
        await store.UpsertNeuronAsync(_brainId, new PersistedNeuronRecord(id, thresholdOverride));
        _brain.State.RegisterNeuron(id, thresholdOverride);
    }

    public async Task<bool> UnregisterNeuronAsync(string neuronId)
    {
        var id = ParseOwnedNeuronId(neuronId);
        var deleted = await store.DeleteNeuronAsync(_brainId, id);
        var removed = _brain.State.UnregisterNeuron(id);
        return deleted || removed;
    }

    public async Task ConnectAsync(OrleansTypedPayload synapse)
    {
        var decoded = codec.DecodeSynapse(synapse);
        await store.UpsertSynapseAsync(_brainId, new PersistedSynapseRecord(decoded.Id, synapse.TypeName, synapse.Utf8Json));
        _brain.State.UpsertSynapse(decoded);
    }

    public async Task<bool> DisconnectAsync(string synapseId)
    {
        if (!SynapseId.TryParse(synapseId, CultureInfo.InvariantCulture, out var id)) { return false; }
        var deleted = await store.DeleteSynapseAsync(_brainId, id);
        var removed = _brain.State.RemoveSynapse(id);
        return deleted || removed;
    }

    public Task<OrleansTypedPayload[]> GetSynapsesAsync()
    {
        var synapses = _brain.State.GetSynapses();
        var encoded = new OrleansTypedPayload[synapses.Count];
        for (var i = 0; i < synapses.Count; i++)
        {
            encoded[i] = codec.EncodeSynapse(synapses[i]);
        }

        return Task.FromResult(encoded);
    }

    public async Task<string> SendAsync(OrleansTypedPayload signal)
    {
        var decoded = codec.DecodeSignal(signal);
        var cause = await _brain.SendAsync(decoded);
        return cause.ToString();
    }

    public async Task<OrleansWireImpulse> AskAsync(OrleansTypedPayload request, string expectedReplyType)
    {
        var decoded = codec.DecodeSignal(request);
        Impulse<Signal>? reply = null;

        await foreach (var impulse in _brain.PropagateAsync(decoded))
        {
            if (reply is null && impulse.Source is not null && MatchesReplyType(impulse.Signal, expectedReplyType))
            {
                reply = impulse;
            }
        }

        if (reply is null)
        {
            throw new InvalidOperationException(
                $"Propagation for '{SignalName.Of(decoded)}' completed without emitting '{expectedReplyType}'.");
        }

        return EncodeWireImpulse(reply.Value);
    }

    public async Task<OrleansWireImpulse[]> PropagateAsync(OrleansTypedPayload signal)
    {
        var decoded = codec.DecodeSignal(signal);
        var list = new List<OrleansWireImpulse>();
        await foreach (var impulse in _brain.PropagateAsync(decoded))
        {
            list.Add(EncodeWireImpulse(impulse));
        }

        return [.. list];
    }

    public async Task LearnAsync(string causeId, float valence)
    {
        var cause = CauseId.Parse(causeId, CultureInfo.InvariantCulture);
        var dirtyIds = await _brain.LearnWithDirtyAsync(cause, Outcome.FromValence(valence));
        for (var i = 0; i < dirtyIds.Count; i++)
        {
            if (!_brain.State.TryGetSynapse(dirtyIds[i], out var synapse) || synapse is null) { continue; }
            var payload = codec.EncodeSynapse(synapse);
            await store.UpsertSynapseAsync(
                _brainId,
                new PersistedSynapseRecord(synapse.Id, payload.TypeName, payload.Utf8Json));
        }
    }

    public Task DeactivateNowAsync()
    {
        DeactivateOnIdle();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
        => _brain is null ? ValueTask.CompletedTask : _brain.DisposeAsync();

    private NeuronId ParseOwnedNeuronId(string neuronId)
    {
        var id = NeuronId.Parse(neuronId, CultureInfo.InvariantCulture);
        if (id.Brain != _brainId)
        {
            throw new ArgumentException($"Neuron '{id}' belongs to brain '{id.Brain}', not '{_brainId}'.", nameof(neuronId));
        }

        return id;
    }

    private bool MatchesReplyType(Signal signal, string expectedReplyType)
        => codec.TryResolveSignalType(expectedReplyType, out var expectedClrType) && expectedClrType is not null
            ? expectedClrType.IsInstanceOfType(signal)
            : string.Equals(SignalName.Of(signal), expectedReplyType, StringComparison.Ordinal);

    private OrleansWireImpulse EncodeWireImpulse(Impulse<Signal> impulse)
        => new(impulse.Cause.ToString(), impulse.Source?.ToString(), codec.EncodeSignal(impulse.Signal));
}
