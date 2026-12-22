using System.Globalization;
using DigitalBrain.Engine;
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

    [Alias("SendCancellableAsync")]
    Task<string> SendAsync(OrleansTypedPayload signal, GrainCancellationToken cancellationToken);

    [Alias("AskAsync")]
    Task<OrleansWireImpulse> AskAsync(OrleansTypedPayload request, string expectedReplyType);

    [Alias("AskCancellableAsync")]
    Task<OrleansWireImpulse> AskAsync(OrleansTypedPayload request, string expectedReplyType, GrainCancellationToken cancellationToken);

    [Alias("PropagateAsync")]
    Task<OrleansWireImpulse[]> PropagateAsync(OrleansTypedPayload signal);

    [Alias("PropagateCancellableAsync")]
    Task<OrleansWireImpulse[]> PropagateAsync(OrleansTypedPayload signal, GrainCancellationToken cancellationToken);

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
    IOptions<BrainOptions>? defaultOptions = null) : Grain, IBrainGraphGrain, IAsyncDisposable
{
    private Brain _brain = null!;
    private BrainId _brainId;

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        _brainId = BrainId.Parse(this.GetPrimaryKeyString(), CultureInfo.InvariantCulture);
        _brain = new Brain(
            _brainId,
            defaultOptions?.Value ?? new BrainOptions(),
            neuronRuntime,
            signalStream,
            ownsInfrastructure: false);

        var neurons = await store.LoadNeuronsAsync(_brainId, cancellationToken);
        foreach (var neuron in neurons)
        {
            _brain.RestoreNeuron(neuron.Id, neuron.ThresholdOverride);
        }

        var synapses = await store.LoadSynapsesAsync(_brainId, cancellationToken);
        foreach (var record in synapses)
        {
            var decoded = codec.DecodeSynapse(new OrleansTypedPayload(record.TypeName, record.SynapseUtf8));
            await _brain.ConnectAsync(decoded, cancellationToken);
        }

        await base.OnActivateAsync(cancellationToken);
    }

    public async Task RegisterNeuronAsync(string neuronId, float? thresholdOverride)
    {
        var id = ParseOwnedNeuronId(neuronId);
        await store.UpsertNeuronAsync(_brainId, new PersistedNeuronRecord(id, thresholdOverride));
        _brain.RestoreNeuron(id, thresholdOverride);
    }

    public async Task<bool> UnregisterNeuronAsync(string neuronId)
    {
        var id = ParseOwnedNeuronId(neuronId);
        var deleted = await store.DeleteNeuronAsync(_brainId, id);
        var removed = _brain.RemoveRestoredNeuron(id);
        return deleted || removed;
    }

    public async Task ConnectAsync(OrleansTypedPayload synapse)
    {
        var decoded = codec.DecodeSynapse(synapse);
        await store.UpsertSynapseAsync(_brainId, new PersistedSynapseRecord(decoded.Id, synapse.TypeName, synapse.Utf8Json));
        await _brain.ConnectAsync(decoded);
    }

    public async Task<bool> DisconnectAsync(string synapseId)
    {
        if (!SynapseId.TryParse(synapseId, CultureInfo.InvariantCulture, out var id)) { return false; }
        var deleted = await store.DeleteSynapseAsync(_brainId, id);
        var existing = await _brain.GetSynapsesAsync();
        var existed = false;
        for (var i = 0; i < existing.Count; i++)
        {
            if (existing[i].Id == id) { existed = true; break; }
        }

        await _brain.DisconnectAsync(id);
        return deleted || existed;
    }

    public async Task<OrleansTypedPayload[]> GetSynapsesAsync()
    {
        var synapses = await _brain.GetSynapsesAsync();
        var encoded = new OrleansTypedPayload[synapses.Count];
        for (var i = 0; i < synapses.Count; i++)
        {
            encoded[i] = codec.EncodeSynapse(synapses[i]);
        }

        return encoded;
    }

    public Task<string> SendAsync(OrleansTypedPayload signal) => SendCoreAsync(signal, CancellationToken.None);

    public Task<string> SendAsync(OrleansTypedPayload signal, GrainCancellationToken cancellationToken)
        => SendCoreAsync(signal, cancellationToken.CancellationToken);

    public Task<OrleansWireImpulse> AskAsync(OrleansTypedPayload request, string expectedReplyType)
        => AskCoreAsync(request, expectedReplyType, CancellationToken.None);

    public Task<OrleansWireImpulse> AskAsync(OrleansTypedPayload request, string expectedReplyType, GrainCancellationToken cancellationToken)
        => AskCoreAsync(request, expectedReplyType, cancellationToken.CancellationToken);

    public Task<OrleansWireImpulse[]> PropagateAsync(OrleansTypedPayload signal)
        => PropagateCoreAsync(signal, CancellationToken.None);

    public Task<OrleansWireImpulse[]> PropagateAsync(OrleansTypedPayload signal, GrainCancellationToken cancellationToken)
        => PropagateCoreAsync(signal, cancellationToken.CancellationToken);

    private async Task<string> SendCoreAsync(OrleansTypedPayload signal, CancellationToken ct)
    {
        var decoded = codec.DecodeSignal(signal);
        var cause = await _brain.SendAsync(decoded, ct);
        return cause.ToString();
    }

    private async Task<OrleansWireImpulse> AskCoreAsync(OrleansTypedPayload request, string expectedReplyType, CancellationToken ct)
    {
        var decoded = codec.DecodeSignal(request);
        Impulse<Signal>? reply = null;

        await foreach (var impulse in _brain.PropagateAsync(decoded, ct))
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

    private async Task<OrleansWireImpulse[]> PropagateCoreAsync(OrleansTypedPayload signal, CancellationToken ct)
    {
        var decoded = codec.DecodeSignal(signal);
        var list = new List<OrleansWireImpulse>();
        await foreach (var impulse in _brain.PropagateAsync(decoded, ct))
        {
            list.Add(EncodeWireImpulse(impulse));
        }

        return [.. list];
    }

    public async Task LearnAsync(string causeId, float valence)
    {
        var cause = CauseId.Parse(causeId, CultureInfo.InvariantCulture);
        var changed = await _brain.LearnAndGetChangedAsync(cause, Outcome.FromValence(valence));
        for (var i = 0; i < changed.Count; i++)
        {
            var synapse = changed[i];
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
